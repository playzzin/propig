package com.propig.app.widget.ui

import android.content.Context
import android.os.Build
import android.util.TypedValue
import android.view.View
import android.widget.RemoteViews
import androidx.compose.runtime.Composable
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.glance.GlanceModifier
import androidx.glance.action.clickable
import androidx.glance.appwidget.AndroidRemoteViews
import androidx.glance.appwidget.cornerRadius
import androidx.glance.background
import androidx.glance.layout.Alignment
import androidx.glance.layout.Column
import androidx.glance.layout.Row
import androidx.glance.layout.Spacer
import androidx.glance.layout.fillMaxWidth
import androidx.glance.layout.height
import androidx.glance.layout.padding
import androidx.glance.layout.width
import androidx.glance.semantics.contentDescription
import androidx.glance.semantics.semantics
import androidx.glance.text.FontWeight
import androidx.glance.text.Text
import androidx.glance.text.TextAlign
import androidx.glance.text.TextStyle
import com.propig.app.R
import com.propig.app.widget.AndroidWidgetContract
import com.propig.app.widget.Weather
import com.propig.app.widget.WidgetGraph
import com.propig.app.widget.WidgetKind
import com.propig.app.widget.WidgetLogic
import com.propig.app.widget.WidgetRepository
import com.propig.app.widget.WidgetState
import com.propig.app.widget.WidgetStore
import java.text.SimpleDateFormat
import java.time.LocalDate
import java.util.Date
import java.util.Locale
import kotlin.math.roundToInt

class ClockWidget : GeuttunWidget(WidgetKind.CLOCK) {
    @Composable
    override fun Content(context: Context, appWidgetId: Int, size: WidgetSize, revision: Long) {
        val config = WidgetStore(context).config(appWidgetId)
        ClockContent(context, WidgetPalettes.of(context, config), size, WidgetRepository.weatherState(context), WidgetGraph.clock(),
            config.sections(WidgetKind.CLOCK))
    }
}

class ClockWidgetReceiver : GeuttunWidgetReceiver() {
    override val glanceAppWidget = ClockWidget()
}

@Composable
fun ClockContent(
    context: Context, palette: WidgetPalette, size: WidgetSize, state: WidgetState<Weather>, now: Long,
    sections: List<String> = AndroidWidgetContract.items(WidgetKind.CLOCK),
) {
    // Sections chosen on the web control tower (`items`). The time itself always shows.
    val showDate = "date" in sections
    val showWeather = "weather" in sections
    val showForecast = "forecast" in sections
    val open = WidgetActions.openApp(context)
    val ready = state as? WidgetState.Ready<Weather>
    val weather = ready?.data?.takeIf { it.hours.isNotEmpty() }
    val hour = WidgetLogic.currentHour(weather, now)
    val temp = hour?.temperature?.let { "${it.roundToInt()}°" }
    val weatherText = when {
        weather != null -> listOfNotNull(weather.city, WidgetLogic.weatherLabel(hour?.icon), temp).joinToString(" ")
        state is WidgetState.SignedOut -> "로그인하면 날씨를 보여 드려요"
        state is WidgetState.Failed -> "날씨를 불러오지 못했어요"
        else -> "날씨 불러오는 중"
    }
    WidgetFrame(palette, if (showWeather) "시계·날씨·달력 위젯. $weatherText" else "시계·달력 위젯") {
        val timeSize = when (size) {
            WidgetSize.SMALL -> 22f
            WidgetSize.SQUARE -> 28f
            WidgetSize.WIDE -> 38f
            WidgetSize.LARGE -> 34f
        }
        Row(modifier = GlanceModifier.fillMaxWidth().defaultWeight().clickable(open), verticalAlignment = Alignment.CenterVertically) {
            // 2x1 is about 110dp wide: digits first, no AM/PM, and only the temperature beside them.
            AndroidRemoteViews(clockViews(context, palette, timeSize, size, showDate), modifier = GlanceModifier.defaultWeight())
            if (showWeather && (size == WidgetSize.SMALL || size.hasActions)) {
                Column(horizontalAlignment = Alignment.End, modifier = GlanceModifier.padding(end = 4.dp)
                    .semantics { contentDescription = weatherText }) {
                    val reading = if (size == WidgetSize.SMALL) temp ?: "—" else (WidgetLogic.weatherSymbol(hour?.icon) + " " + (temp ?: "—")).trim()
                    Text(reading, maxLines = 1,
                        style = TextStyle(color = palette.text, fontSize = if (size == WidgetSize.SMALL) 16.sp else 24.sp, fontWeight = FontWeight.Bold))
                    if (size.hasActions && weather != null) {
                        val range = WidgetLogic.dayRange(weather, now)
                        Text(listOfNotNull(weather.city, range?.let { "${it.first}° / ${it.second}°" }).joinToString(" · "), maxLines = 1,
                            style = TextStyle(color = palette.textSecondary, fontSize = 12.sp))
                        hour?.rain?.let { Text("강수 $it%", maxLines = 1, style = TextStyle(color = palette.textSecondary, fontSize = 12.sp)) }
                    }
                }
            }
        }
        if (showWeather && size == WidgetSize.SQUARE) {
            Text(weatherText, maxLines = 1, modifier = GlanceModifier.padding(horizontal = 4.dp, vertical = 4.dp),
                style = TextStyle(color = palette.textSecondary, fontSize = 12.sp))
        }
        if (showWeather && size.hasActions && weather == null) {
            Text(weatherText, maxLines = 1, modifier = GlanceModifier.padding(4.dp), style = TextStyle(color = palette.textSecondary, fontSize = 12.sp))
        }
        if (size.hasActions) {
            Spacer(GlanceModifier.height(4.dp))
            ClockCalendar(palette, LocalDate.parse(WidgetLogic.today(now)), month = size == WidgetSize.LARGE)
        }
        if (showForecast && size == WidgetSize.LARGE && weather != null) {
            Spacer(GlanceModifier.height(5.dp))
            val format = SimpleDateFormat("H시", Locale.KOREAN)
            val next = weather.hours.filter { it.time > now }.filterIndexed { index, _ -> index % 3 == 0 }.take(6)
            Row(modifier = GlanceModifier.fillMaxWidth()) {
                next.forEach { item ->
                    Column(horizontalAlignment = Alignment.CenterHorizontally, modifier = GlanceModifier.defaultWeight()
                        .semantics { contentDescription = "${format.format(Date(item.time))} ${WidgetLogic.weatherLabel(item.icon)} ${item.temperature?.roundToInt() ?: "—"}도" }) {
                        Text(format.format(Date(item.time)), maxLines = 1, style = TextStyle(color = palette.textSecondary, fontSize = 10.sp))
                        Text("${WidgetLogic.weatherSymbol(item.icon)} ${item.temperature?.let { "${it.roundToInt()}°" } ?: "—"}",
                            maxLines = 1, style = TextStyle(color = palette.text, fontSize = 10.sp, fontWeight = FontWeight.Medium))
                    }
                }
            }
        }
        if ((showWeather || showForecast) && ready != null && size != WidgetSize.SMALL) StatusLine(palette, ready.offline, ready.updatedAt, ready.notice)
    }
}

@Composable
private fun ClockCalendar(palette: WidgetPalette, today: LocalDate, month: Boolean) {
    val start = if (month) today.withDayOfMonth(1) else today
    val firstSunday = start.minusDays((start.dayOfWeek.value % 7).toLong())
    val weeks = if (month) (start.dayOfWeek.value % 7 + start.lengthOfMonth() + 6) / 7 else 1
    val caption = if (month) "${today.year}년 ${today.monthValue}월" else "이번 주"
    Column(GlanceModifier.fillMaxWidth().background(palette.surface).cornerRadius(8.dp)
        .padding(horizontal = 4.dp, vertical = 3.dp).semantics { contentDescription = "$caption 달력" }) {
        if (month) Text(caption, modifier = GlanceModifier.padding(start = 4.dp, bottom = 2.dp),
            style = TextStyle(color = palette.text, fontSize = 11.sp, fontWeight = FontWeight.Bold))
        Row(GlanceModifier.fillMaxWidth()) {
            listOf("일", "월", "화", "수", "목", "금", "토").forEach { weekday ->
                Text(weekday, modifier = GlanceModifier.defaultWeight(),
                    style = TextStyle(color = palette.textSecondary, fontSize = 9.sp, textAlign = TextAlign.Center))
            }
        }
        repeat(weeks) { week ->
            Row(GlanceModifier.fillMaxWidth()) {
                repeat(7) { column ->
                    val day = firstSunday.plusDays((week * 7 + column).toLong())
                    val isToday = day == today
                    val label = "${day.monthValue}월 ${day.dayOfMonth}일"
                    val cell = GlanceModifier.defaultWeight().padding(horizontal = 2.dp)
                        .semantics { contentDescription = if (isToday) "오늘 $label" else label }
                    Text(day.dayOfMonth.toString(), maxLines = 1,
                        modifier = if (isToday) cell.background(palette.accent).cornerRadius(4.dp) else cell,
                        style = TextStyle(color = when {
                            isToday -> palette.onAccent
                            month && day.month != today.month -> palette.textSecondary
                            else -> palette.text
                        }, fontSize = 10.sp, fontWeight = if (isToday) FontWeight.Bold else FontWeight.Normal,
                            textAlign = TextAlign.Center))
                }
            }
        }
    }
}

/** Date line formats of the 2×2 clock: short weekday (E) in both hour formats. */
const val SQUARE_DATE_12H = "a M/d E"
const val SQUARE_DATE_24H = "M/d E"
/** 2×2 without the date section: the line keeps only AM/PM. */
const val SQUARE_AMPM_ONLY = "a"
/** 4×2 and 4×4 (and widget_clock_time.xml): the full weekday. */
const val LONG_DATE = "M월 d일 EEEE"

/** The time itself is a RemoteViews TextClock so it ticks without waking the app. */
internal fun clockViews(context: Context, palette: WidgetPalette, timeSp: Float, size: WidgetSize, showDate: Boolean = true): RemoteViews {
    val views = RemoteViews(context.packageName, R.layout.widget_clock_time)
    views.setTextViewTextSize(R.id.widget_clock_time, TypedValue.COMPLEX_UNIT_SP, timeSp)
    // 2x1: digits only. 2x2 (~94dp inside): AM/PM moves to the start of the date line so the digits keep their room,
    // and the date is short in both hour formats. The 24-hour format kept the long "M월 d일 EEEE", so an English
    // weekday ("Wednesday") was squeezed on 2x2.
    // Without the `date` section the 2x2 line keeps only AM/PM (12-hour), which has no other place there.
    val dateLine = size != WidgetSize.SMALL && (showDate || size == WidgetSize.SQUARE)
    views.setViewVisibility(R.id.widget_clock_date, if (dateLine) View.VISIBLE else View.GONE)
    views.setViewVisibility(R.id.widget_clock_ampm, if (size == WidgetSize.SMALL || size == WidgetSize.SQUARE) View.GONE else View.VISIBLE)
    // Set for every size: a host may re-apply these views onto the ones it inflated for another size.
    val format12 = when {
        size == WidgetSize.SQUARE && !showDate -> SQUARE_AMPM_ONLY
        size == WidgetSize.SQUARE -> SQUARE_DATE_12H
        else -> LONG_DATE
    }
    val format24 = when {
        size == WidgetSize.SQUARE && !showDate -> ""
        size == WidgetSize.SQUARE -> SQUARE_DATE_24H
        else -> LONG_DATE
    }
    views.setCharSequence(R.id.widget_clock_date, "setFormat12Hour", format12)
    views.setCharSequence(R.id.widget_clock_date, "setFormat24Hour", format24)
    val (day, night) = palette.textPair
    for (id in intArrayOf(R.id.widget_clock_time, R.id.widget_clock_ampm, R.id.widget_clock_date)) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) views.setColorInt(id, "setTextColor", day, night)
        else views.setTextColor(id, if (WidgetPalettes.isNight(context)) night else day)
    }
    return views
}
