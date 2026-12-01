package com.propig.app.widget

import android.app.Activity
import android.appwidget.AppWidgetManager
import android.content.Context
import android.content.Intent
import android.widget.CheckBox
import android.widget.RadioButton
import android.widget.SeekBar
import androidx.test.core.app.ActivityScenario
import com.propig.app.R
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class WidgetConfigActivityTest {
    private lateinit var context: Context

    @Before fun setUp() {
        context = TestGraph.install()
        val day = HabitDay(TestGraph.TODAY, listOf(HabitDef("h1", "물 마시기", 0, "check"), HabitDef("h2", "스트레칭", 1, "check")), emptySet(), emptySet())
        WidgetStore(context).putEntry("habit", CacheEntry("uid-a", 1, false, null, day.toJson()))
        WidgetStore(context).putEntry("memo", CacheEntry("uid-a", 1, false, null, JSONObject().put("notes", JSONArray(listOf(
            MemoNote("m1", "오래된 메모", false, false, 1).toJson(), MemoNote("m2", "고정 메모", true, false, 2).toJson(),
        )))))
    }

    private fun launch(kind: WidgetKind, id: Int) = ActivityScenario.launchActivityForResult<WidgetConfigActivity>(
        Intent(context, WidgetConfigActivity::class.java)
            .putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id)
            .putExtra(WidgetConfigActivity.EXTRA_KIND, kind.id),
    )

    @Test fun savesHabitsThemeAndOpacityForThisWidgetOnly() {
        val scenario = launch(WidgetKind.HABIT, 41)
        scenario.onActivity { activity ->
            val root = activity.window.decorView
            (root.findViewWithTag<CheckBox>("habit:h2")).performClick() // h1 and h2 preselected → h1 only
            root.findViewWithTag<RadioButton>("theme:device").performClick()
            activity.findViewById<SeekBar>(R.id.widget_config_opacity).progress = 4 // 80%
            activity.findViewById<android.widget.Button>(R.id.widget_config_save).performClick()
        }
        assertEquals(Activity.RESULT_OK, scenario.result.resultCode)
        assertEquals(41, scenario.result.resultData.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, -1))
        val saved = WidgetStore(context).config(41)
        assertEquals(listOf("h1"), saved.habits)
        assertEquals(WidgetTheme.DEVICE, saved.theme)
        assertEquals(80, saved.opacity)
        assertEquals(WidgetConfig(), WidgetStore(context).config(42))
    }

    @Test fun memoChoiceDefaultsToThePinnedMemo() {
        val scenario = launch(WidgetKind.MEMO, 51)
        scenario.onActivity { activity ->
            assertTrue(activity.window.decorView.findViewWithTag<RadioButton>("memo:m2").isChecked)
            activity.window.decorView.findViewWithTag<RadioButton>("memo:m1").performClick()
            activity.findViewById<android.widget.Button>(R.id.widget_config_save).performClick()
        }
        assertEquals("m1", WidgetStore(context).config(51).memoId)
    }

    @Test fun leavingWithoutSavingCancels() {
        val scenario = launch(WidgetKind.TODO, 61)
        scenario.onActivity { it.finish() }
        assertEquals(Activity.RESULT_CANCELED, scenario.result.resultCode)
        assertTrue(!WidgetStore(context).hasConfig(61))
    }
}
