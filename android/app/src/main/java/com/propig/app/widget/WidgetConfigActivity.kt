package com.propig.app.widget

import android.app.Activity
import android.appwidget.AppWidgetManager
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.CheckBox
import android.widget.LinearLayout
import android.widget.RadioButton
import android.widget.RadioGroup
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.lifecycle.lifecycleScope
import com.propig.app.R
import kotlinx.coroutines.launch

/**
 * Shown when a widget is added (and from 위젯 설정 on Android 12+). Saves the theme, opacity and the habits or memo
 * for this one widget. Habit and memo choices come from the device cache; the memo text never leaves the device.
 */
class WidgetConfigActivity : AppCompatActivity() {
    private var appWidgetId = AppWidgetManager.INVALID_APPWIDGET_ID
    private lateinit var kind: WidgetKind
    private lateinit var store: WidgetStore
    private lateinit var body: LinearLayout
    private var theme = WidgetTheme.TOKEN
    private var opacity = 100
    private var habits: MutableList<String>? = null
    private var memoId: String? = null
    private var marketHidden: MutableList<String>? = null
    private var marketLimit = 0
    private var loading = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        appWidgetId = intent.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, AppWidgetManager.INVALID_APPWIDGET_ID)
        // Leaving without saving cancels the placement (before Android 12) exactly like the system expects.
        setResult(Activity.RESULT_CANCELED, resultIntent())
        val found = WidgetUpdater.kindOf(this, appWidgetId) ?: WidgetKind.byId(intent.getStringExtra(EXTRA_KIND))
        if (appWidgetId == AppWidgetManager.INVALID_APPWIDGET_ID || found == null) {
            finish()
            return
        }
        kind = found
        store = WidgetStore(this)
        val saved = store.config(appWidgetId)
        theme = saved.theme
        opacity = saved.opacity
        habits = saved.habits?.toMutableList()
        memoId = saved.memoId
        marketHidden = saved.marketHidden?.toMutableList()
        marketLimit = saved.marketLimit
        title = "${kind.title} 위젯 설정"

        body = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(20), dp(20), dp(20))
        }
        setContentView(ScrollView(this).apply { addView(body, ViewGroup.LayoutParams(-1, -2)) })
        render()
        loadChoicesIfNeeded()
    }

    private fun loadChoicesIfNeeded() {
        val scope = when (kind) {
            WidgetKind.HABIT -> "habit"
            WidgetKind.MEMO -> "memo"
            WidgetKind.MARKET -> "market"
            else -> return
        }
        val uid = WidgetGraph.uid(this) ?: return
        if (store.entry(scope, uid)?.payload != null) return
        loading = true
        render()
        lifecycleScope.launch {
            WidgetRepository.refresh(applicationContext, setOf(scope), onlyInstalled = false)
            loading = false
            if (!isFinishing) render()
        }
    }

    private fun render() {
        body.removeAllViews()
        heading("${kind.title} 위젯 설정", 20f)
        when (kind) {
            WidgetKind.HABIT -> habitSection()
            WidgetKind.MEMO -> memoSection()
            WidgetKind.MARKET -> marketSection()
            else -> Unit
        }
        themeSection()
        opacitySection()
        body.addView(Button(this).apply {
            id = R.id.widget_config_save
            text = "저장"
            minHeight = dp(48)
            setOnClickListener { save() }
        }, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(24) })
    }

    private fun habitSection() {
        heading("표시할 습관", 16f)
        val uid = WidgetGraph.uid(this)
        val day = store.habitDay(uid)
        val choices = day?.habits?.filter { it.checkable }?.sortedBy { it.order }.orEmpty()
        when {
            uid == null -> note("그뚠앱에서 로그인하면 습관을 고를 수 있어요.")
            loading -> note("습관을 불러오는 중…")
            choices.isEmpty() -> note("체크형 습관이 없어요. 앱에서 추가한 뒤 다시 설정하세요.")
            else -> {
                val selected = habits ?: WidgetRepository.legacySelection(this)?.toMutableList() ?: choices.take(5).map { it.id }.toMutableList()
                habits = selected.toMutableList()
                for (habit in choices) {
                    body.addView(CheckBox(this).apply {
                        text = habit.name
                        minHeight = dp(48)
                        isChecked = habit.id in selected
                        tag = "habit:" + habit.id
                        setOnCheckedChangeListener { _, checked ->
                            val list = habits ?: mutableListOf()
                            if (checked) list += habit.id else list -= habit.id
                            habits = list
                        }
                    })
                }
            }
        }
    }

    private fun memoSection() {
        heading("표시할 메모", 16f)
        val uid = WidgetGraph.uid(this)
        val notes = store.memos(uid).orEmpty().sortedWith(compareByDescending<MemoNote> { it.pinned }.thenByDescending { it.updatedAt })
        when {
            uid == null -> note("그뚠앱에서 로그인하면 메모를 고를 수 있어요.")
            loading -> note("메모를 불러오는 중…")
            notes.isEmpty() -> note("메모가 없어요. 앱에서 메모를 만든 뒤 다시 설정하세요.")
            else -> {
                val current = memoId ?: WidgetLogic.defaultMemo(notes)?.id
                memoId = current
                val group = RadioGroup(this)
                notes.take(30).forEachIndexed { index, memo ->
                    group.addView(RadioButton(this).apply {
                        id = View.generateViewId()
                        text = (if (memo.pinned) "📌 " else "") + memo.title.ifEmpty { "(빈 메모)" }.take(60)
                        minHeight = dp(48)
                        tag = "memo:" + memo.id
                        isChecked = memo.id == current
                        setOnClickListener { memoId = memo.id }
                    })
                    if (index == 0 && current == null) memoId = memo.id
                }
                body.addView(group)
            }
        }
    }

    /** Which watch-list items this widget shows (unchecked ones are stored as hidden) and how many at most. */
    private fun marketSection() {
        heading("표시할 종목", 16f)
        val uid = WidgetGraph.uid(this)
        val list = store.marketSnapshot(uid)?.watchlist.orEmpty()
        when {
            uid == null -> note("그뚠앱에서 로그인하면 종목을 고를 수 있어요.")
            loading -> note("관심 종목을 불러오는 중…")
            list.isEmpty() -> note("관심 종목이 아직 없어요. 앱의 국내 증시에서 종목을 고른 뒤 다시 설정하세요.")
            else -> for (item in list) {
                body.addView(CheckBox(this).apply {
                    text = if (item.kind == "stock") "${item.name} (${item.code})" else item.name
                    minHeight = dp(48)
                    isChecked = item.code !in marketHidden.orEmpty()
                    tag = "market:" + item.code
                    setOnCheckedChangeListener { _, checked ->
                        val hidden = marketHidden ?: mutableListOf()
                        if (checked) hidden -= item.code else if (item.code !in hidden) hidden += item.code
                        marketHidden = hidden
                    }
                })
            }
        }
        heading("최대 표시 개수", 16f)
        val group = RadioGroup(this)
        for (limit in WidgetConfig.MARKET_LIMITS) {
            group.addView(RadioButton(this).apply {
                id = View.generateViewId()
                tag = "market-limit:$limit"
                text = if (limit == 0) "위젯 크기에 맞게" else "${limit}개"
                minHeight = dp(48)
                isChecked = limit == marketLimit
                setOnClickListener { marketLimit = limit }
            })
        }
        body.addView(group)
        note("시세는 그뚠앱 대시보드가 받아 온 값만 보여 줘요. 위젯은 인증키를 쓰지 않고 시세를 직접 조회하지 않아요.")
    }

    private fun themeSection() {
        heading("테마", 16f)
        val group = RadioGroup(this)
        for (option in WidgetTheme.entries) {
            val available = option != WidgetTheme.DEVICE || Build.VERSION.SDK_INT >= Build.VERSION_CODES.S
            group.addView(RadioButton(this).apply {
                id = View.generateViewId()
                tag = "theme:" + option.id
                text = if (available) option.label else option.label + " (Android 12 이상)"
                isEnabled = available
                minHeight = dp(48)
                isChecked = option == theme
                setOnClickListener { theme = option }
            })
        }
        body.addView(group)
    }

    private fun opacitySection() {
        val label = heading("배경 불투명도 $opacity%", 16f)
        body.addView(SeekBar(this).apply {
            id = R.id.widget_config_opacity
            contentDescription = "배경 불투명도"
            max = (100 - WidgetConfig.MIN_OPACITY) / 10
            progress = (opacity - WidgetConfig.MIN_OPACITY) / 10
            minimumHeight = dp(48)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(bar: SeekBar, value: Int, fromUser: Boolean) {
                    opacity = WidgetConfig.MIN_OPACITY + value * 10
                    label.text = "배경 불투명도 $opacity%"
                }
                override fun onStartTrackingTouch(bar: SeekBar) = Unit
                override fun onStopTrackingTouch(bar: SeekBar) = Unit
            })
        }, LinearLayout.LayoutParams(-1, dp(48)))
    }

    private fun save() {
        val stored = store.config(appWidgetId)
        // Picking 휴대폰 배경색 here is the newest explicit choice: it drops the web's widget theme override, which
        // the phone's colours would not show anyway. The web's sections (items) stay.
        val override = if (theme == WidgetTheme.DEVICE && stored.theme != WidgetTheme.DEVICE) ThemeChoice() else stored.themeOverride
        val saved = stored.copy(
            theme = theme,
            opacity = opacity,
            habits = if (kind == WidgetKind.HABIT) habits?.toList() else null,
            memoId = if (kind == WidgetKind.MEMO) memoId else null,
            marketHidden = if (kind == WidgetKind.MARKET) marketHidden?.toList() else null,
            marketLimit = if (kind == WidgetKind.MARKET) marketLimit else 0,
            themeOverride = override,
        )
        store.putConfig(appWidgetId, saved)
        setResult(Activity.RESULT_OK, resultIntent())
        val app = applicationContext
        lifecycleScope.launch { WidgetUpdater.update(app, setOf(kind)) }
        WidgetWork.schedule(app)
        WidgetWork.account(app)
        finish()
    }

    private fun resultIntent() = Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, appWidgetId)

    private fun heading(text: String, size: Float): TextView = TextView(this).apply {
        this.text = text
        textSize = size
        setTypeface(typeface, android.graphics.Typeface.BOLD)
        gravity = Gravity.START
        setPadding(0, dp(16), 0, dp(8))
        body.addView(this)
    }

    private fun note(text: String) {
        body.addView(TextView(this).apply { this.text = text; textSize = 14f; setPadding(0, dp(4), 0, dp(4)) })
    }

    private fun dp(value: Int) = (value * resources.displayMetrics.density).toInt()

    companion object {
        /** Test and preview fallback when the system has no provider for the ID. */
        const val EXTRA_KIND = "com.propig.app.widget.KIND"
    }
}
