package com.propig.app;

import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import androidx.core.view.ViewCompat;
import com.getcapacitor.BridgeActivity;
import com.google.firebase.auth.FirebaseAuth;

public class MainActivity extends BridgeActivity {
    public static final String OPEN_DASHBOARD = "com.propig.app.OPEN_DASHBOARD";
    /** 관심 종목 widget: the market screen, which fetches quotes even when 국내 증시 is not on the dashboard. */
    public static final String OPEN_MARKET = "com.propig.app.OPEN_MARKET";
    public static final String MARKET_PATH = "/propig/market";
    /** The retired 오늘 습관 widget's notice: the habit tracker. */
    public static final String OPEN_HABITS = "com.propig.app.OPEN_HABITS";
    public static final String HABITS_PATH = "/habit-tracker";
    /** Account deletion (Play policy): the launcher shortcut opens the deletion screen inside the app. */
    public static final String OPEN_ACCOUNT_DELETION = "com.propig.app.OPEN_ACCOUNT_DELETION";
    public static final String ACCOUNT_DELETION_PATH = "/propig/account-deletion";
    private final FirebaseAuth.AuthStateListener habitAccountChanged = ignored -> com.propig.app.widget.GeuttunWidgets.nativeAuthChanged(this);

    @Override public void onStart() {
        super.onStart();
        FirebaseAuth.getInstance().addAuthStateListener(habitAccountChanged);
    }

    @Override public void onStop() {
        FirebaseAuth.getInstance().removeAuthStateListener(habitAccountChanged);
        super.onStop();
    }

    @Override protected void onCreate(Bundle state) {
        registerPlugin(DashboardWidgetPlugin.class);
        super.onCreate(state);
        // Up to Android 14 the system keeps the page between the status and navigation bars and paints both. Since 8.5.2
        // Capacitor replaces that on every version and leaves the bars in the window background: white around this dark app,
        // with unreadable icons after a switch to dark mode (ionic-team/capacitor#8724). Android 15 and later need its listener.
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.VANILLA_ICE_CREAM) {
            ViewCompat.setOnApplyWindowInsetsListener(getWindow().getDecorView(), null);
        }
        // A cold start from the 관심 종목 widget (or the retired 오늘 습관 notice) goes to its screen instead of the start page.
        if (state == null) open(getIntent());
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        if (OPEN_DASHBOARD.equals(intent.getAction()) && bridge != null) {
            bridge.getWebView().loadUrl(bridge.getAppUrl());
        } else {
            open(intent);
        }
    }

    private void open(Intent intent) {
        if (intent == null || bridge == null) return;
        if (OPEN_MARKET.equals(intent.getAction())) bridge.getWebView().loadUrl(marketUrl(bridge.getAppUrl()));
        else if (OPEN_HABITS.equals(intent.getAction())) bridge.getWebView().loadUrl(habitsUrl(bridge.getAppUrl()));
        else if (OPEN_ACCOUNT_DELETION.equals(intent.getAction())) bridge.getWebView().loadUrl(appPath(bridge.getAppUrl(), ACCOUNT_DELETION_PATH));
    }

    /** The market screen on the app's own web origin (never another host). */
    public static String marketUrl(String appUrl) {
        return appPath(appUrl, MARKET_PATH);
    }

    /** The habit tracker on the app's own web origin (never another host). */
    public static String habitsUrl(String appUrl) {
        return appPath(appUrl, HABITS_PATH);
    }

    /** [path] on the app's own web origin (never another host). */
    public static String appPath(String appUrl, String path) {
        return Uri.parse(appUrl).buildUpon().encodedPath(path).clearQuery().fragment(null).build().toString();
    }
}
