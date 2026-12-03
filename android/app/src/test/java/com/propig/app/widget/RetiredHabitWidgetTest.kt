package com.propig.app.widget

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProviderInfo
import android.content.ComponentName
import android.content.Context
import android.content.pm.PackageManager
import androidx.glance.appwidget.testing.unit.hasStartActivityClickAction
import androidx.glance.appwidget.testing.unit.runGlanceAppWidgetUnitTest
import androidx.glance.testing.unit.hasTextEqualTo
import com.propig.app.HabitWidget
import com.propig.app.MainActivity
import com.propig.app.R
import com.propig.app.widget.ui.RetiredHabitContent
import com.propig.app.widget.ui.RetiredHabitGlanceWidget
import com.propig.app.widget.ui.WidgetActions
import com.propig.app.widget.ui.WidgetPalettes
import com.propig.app.widget.ui.WidgetSize
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.xmlpull.v1.XmlPullParser

/**
 * 오늘 습관 is retired: the 1.1 provider stays so placed copies keep drawing, hidden from the picker, and a placed
 * copy shows a notice that opens the habit tracker. Its data scope stays for 오늘 요약.
 */
@RunWith(RobolectricTestRunner::class)
class RetiredHabitWidgetTest {
    private lateinit var context: Context
    private val sizes = mapOf(
        WidgetSize.SMALL to WidgetSize.SMALL_SIZE, WidgetSize.SQUARE to WidgetSize.SQUARE_SIZE,
        WidgetSize.WIDE to WidgetSize.WIDE_SIZE, WidgetSize.LARGE to WidgetSize.LARGE_SIZE,
    )

    @Before fun setUp() {
        context = TestGraph.install()
    }

    @Test fun providerStaysRegisteredButHiddenFromThePicker() {
        // Removing the receiver would leave placed copies as "위젯을 불러올 수 없음".
        val receiver = context.packageManager.getReceiverInfo(ComponentName(context, HabitWidget::class.java), PackageManager.GET_META_DATA)
        assertEquals("com.propig.app.HabitWidget", receiver.name)
        assertEquals(R.xml.habit_widget, receiver.metaData.getInt(AppWidgetManager.META_DATA_APPWIDGET_PROVIDER))

        val parser = context.resources.getXml(R.xml.habit_widget)
        do { /* skip to the root element */ } while (parser.next() != XmlPullParser.START_TAG)
        assertEquals("appwidget-provider", parser.name)
        val android = "http://schemas.android.com/apk/res/android"
        // Asks the launcher to leave it out of the picker (API 28+, a hint); no other feature flag (no reconfigure).
        assertEquals(AppWidgetProviderInfo.WIDGET_FEATURE_HIDE_FROM_PICKER, parser.getAttributeIntValue(android, "widgetFeatures", 0))
        // Android 7.0-8.1 still list it: no configuration screen, placing it shows the notice at once.
        assertNull(parser.getAttributeValue(android, "configure"))
        assertEquals("오늘 습관 (제공 종료)", context.getString(R.string.habit_widget_name))
    }

    @Test fun aPlacedCopyDrawsTheNotice() {
        assertEquals("the 1.1 receiver draws the notice, not habit data", RetiredHabitGlanceWidget::class.java, HabitWidget().glanceAppWidget.javaClass)
        val palette = WidgetPalettes.of(context, WidgetConfig())
        val tracker = WidgetActions.habitsIntent(context)
        for ((size, dp) in sizes) runGlanceAppWidgetUnitTest {
            setAppWidgetSize(dp)
            setContext(context)
            provideComposable { RetiredHabitContent(context, palette, size) }
            if (size == WidgetSize.SMALL) {
                onNode(hasTextEqualTo("제공 종료")).assertExists()
                onNode(hasTextEqualTo("습관 트래커 ›")).assertExists()
            } else if (size == WidgetSize.SQUARE) {
                onNode(hasTextEqualTo("제공 종료")).assertExists()
                onNode(hasTextEqualTo("‘오늘 요약’에서 습관을 볼 수 있어요")).assertExists()
                onNode(hasTextEqualTo("습관 트래커 ›")).assertExists()
            } else {
                onNode(hasTextEqualTo("이 위젯은 더 이상 제공되지 않아요")).assertExists()
                onNode(hasTextEqualTo("‘오늘 요약’ 위젯에서 습관을 볼 수 있어요")).assertExists()
                onNode(hasTextEqualTo(RetiredWidgets.HABIT_ACTION)).assertExists()
            }
            onNode(hasStartActivityClickAction(tracker)).assertExists()
        }
    }

    @Test fun aTapOpensTheHabitTracker() {
        val intent = WidgetActions.habitsIntent(context)
        assertEquals(MainActivity.OPEN_HABITS, intent.action)
        assertEquals("com.propig.app.MainActivity", intent.component!!.className)
        assertEquals("https://propig-63524.firebaseapp.com/habit-tracker",
            MainActivity.habitsUrl("https://propig-63524.firebaseapp.com/propig?x=1#top"))
        assertEquals("https://propig-63524--pr151.web.app/habit-tracker", MainActivity.habitsUrl("https://propig-63524--pr151.web.app"))
    }

    @Test fun aPlacedCopyIsNotAWidgetKindAndIsNotReported() {
        val manager = shadowOf(AppWidgetManager.getInstance(context))
        val info = AppWidgetProviderInfo().apply { provider = ComponentName(context, HabitWidget::class.java) }
        manager.addInstalledProvider(info)
        manager.addBoundWidget(7, info)

        assertArrayEquals(intArrayOf(7), RetiredWidgets.habitIds(context))
        // Not reported to the control tower (its earlier copy is deleted on the next upload) and starts no schedule.
        assertTrue(WidgetUpdater.instances(context).isEmpty())
        assertTrue(WidgetUpdater.installedKinds(context).isEmpty())
        assertTrue(HabitWidget::class.java !in WidgetUpdater.receivers.values)
        assertNull(WidgetKind.byId(RetiredWidgets.HABIT_ID))
    }

    @Test fun habitDataStaysForTheSummary() {
        assertEquals(setOf("habit"), RefreshScopes.parse("habit"))
        assertEquals(setOf(WidgetKind.SUMMARY), WidgetKind.affectedBy(setOf("habit")))
        assertEquals(setOf("todo", "habit"), WidgetKind.SUMMARY.dataScopes)
        assertEquals(listOf("todo", "habit"), AndroidWidgetContract.items(WidgetKind.SUMMARY))
        assertTrue("the periodic refresh still reads habits", "habit" in RefreshScopes.ALL_DATA)
    }
}
