package com.propig.app.widget

import android.os.Bundle
import android.text.InputFilter
import android.view.Gravity
import android.view.KeyEvent
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import androidx.lifecycle.lifecycleScope
import com.propig.app.R
import kotlinx.coroutines.launch

/**
 * The small window a widget's + opens: one line for a new to-do or for the end of a memo. It is a dialog-themed
 * activity in its own task, so the dashboard does not open.
 */
class QuickInputActivity : AppCompatActivity() {
    private lateinit var input: EditText
    private var submitting = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val mode = intent.getStringExtra(EXTRA_MODE)
        val memoId = intent.getStringExtra(EXTRA_MEMO)
        if (WidgetGraph.uid(this) == null) {
            Toast.makeText(this, "그뚠앱을 열어 로그인하세요", Toast.LENGTH_SHORT).show()
            finish()
            return
        }
        if (mode != MODE_TODO && !(mode == MODE_MEMO && memoId != null)) {
            finish()
            return
        }
        setTitle(if (mode == MODE_TODO) "오늘 할 일 추가" else "메모에 한 줄 추가")
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_VISIBLE)

        val pad = dp(20)
        input = EditText(this).apply {
            id = R.id.widget_quick_input
            hint = if (mode == MODE_TODO) "할 일" else "추가할 내용"
            contentDescription = hint
            isSingleLine = true
            minHeight = dp(48)
            filters = arrayOf(InputFilter.LengthFilter(QUICK_TEXT_MAX_LENGTH))
            imeOptions = EditorInfo.IME_ACTION_DONE
            setOnEditorActionListener { _, action, event ->
                if (action == EditorInfo.IME_ACTION_DONE || event?.keyCode == KeyEvent.KEYCODE_ENTER) { submit(mode, memoId); true } else false
            }
        }
        val cancel = Button(this, null, android.R.attr.buttonBarButtonStyle).apply {
            text = "취소"; minHeight = dp(48); minWidth = dp(64)
            setOnClickListener { finish() }
        }
        val add = Button(this, null, android.R.attr.buttonBarButtonStyle).apply {
            id = R.id.widget_quick_submit
            text = "추가"; minHeight = dp(48); minWidth = dp(64)
            setOnClickListener { submit(mode, memoId) }
        }
        val buttons = LinearLayout(this).apply {
            gravity = Gravity.END
            addView(cancel)
            addView(add)
        }
        setContentView(LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad, pad, dp(8))
            addView(TextView(this@QuickInputActivity).apply {
                text = title
                textSize = 18f
                setPadding(0, 0, 0, dp(12))
            })
            addView(input, LinearLayout.LayoutParams(dp(280), -2))
            addView(buttons, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(12) })
        })
        input.requestFocus()
    }

    private fun submit(mode: String?, memoId: String?) {
        if (submitting) return
        val text = WidgetLogic.cleanLine(input.text.toString())
        if (text == null) {
            input.error = "1자 이상 ${QUICK_TEXT_MAX_LENGTH}자 이하로 입력하세요"
            return
        }
        submitting = true
        val app = applicationContext
        lifecycleScope.launch {
            val queued = if (mode == MODE_TODO) WidgetRepository.addTodo(app, text) else WidgetRepository.appendMemo(app, memoId!!, text)
            if (queued == null) Toast.makeText(app, "그뚠앱을 열어 로그인하세요", Toast.LENGTH_SHORT).show()
            finish()
        }
    }

    private fun dp(value: Int) = (value * resources.displayMetrics.density).toInt()

    companion object {
        const val EXTRA_MODE = "com.propig.app.widget.MODE"
        const val EXTRA_MEMO = "com.propig.app.widget.MEMO"
        const val MODE_TODO = "todo"
        const val MODE_MEMO = "memo"
    }
}
