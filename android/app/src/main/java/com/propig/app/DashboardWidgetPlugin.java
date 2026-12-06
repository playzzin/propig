package com.propig.app;

import android.appwidget.AppWidgetManager;
import android.content.ComponentName;
import android.os.Build;
import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.propig.app.widget.GeuttunWidgets;
import java.util.Map;

/** Bridge between the web dashboard and the home screen widgets (src/app/propig/_lib/mobileDashboardWidget.ts). */
@CapacitorPlugin(name = "DashboardWidget")
public final class DashboardWidgetPlugin extends Plugin {
    @PluginMethod public void setAccount(PluginCall call) {
        GeuttunWidgets.setAccount(getContext(), call.getString("uid"));
        call.resolve();
    }

    @PluginMethod public void publish(PluginCall call) {
        String uid = call.getString("uid");
        String day = call.getString("date");
        Integer todoDone = call.getInt("todoDone"), todoTotal = call.getInt("todoTotal");
        Integer habitDone = call.getInt("habitDone"), habitTotal = call.getInt("habitTotal");
        if (uid != null && day != null && validCount(todoDone, todoTotal) && validCount(habitDone, habitTotal)) {
            GeuttunWidgets.publishSummary(getContext(), uid, day, todoDone, todoTotal, habitDone, habitTotal);
        }
        call.resolve();
    }

    /**
     * 관심 종목 snapshot built by the dashboard from quotes it already received: the watch list, names, closes,
     * changes and the receive time. The native side keeps only those allow-listed fields (MarketLogic.sanitize).
     */
    @PluginMethod public void publishMarket(PluginCall call) {
        GeuttunWidgets.publishMarket(getContext(), call.getString("uid"), call.getData().toString());
        call.resolve();
    }

    /** Native device ID and app version for users/{uid}/devices (adopts the dashboard's earlier ID once). */
    @PluginMethod public void device(PluginCall call) {
        String uid = call.getString("uid");
        if (uid == null || uid.isEmpty()) {
            call.reject("uid required");
            return;
        }
        JSObject result = new JSObject();
        for (Map.Entry<String, String> entry : GeuttunWidgets.deviceInfo(getContext(), uid, call.getString("deviceId")).entrySet()) {
            result.put(entry.getKey(), entry.getValue());
        }
        call.resolve(result);
    }

    /** Runs before the native sign-out: removes the push target and clears the widgets. */
    @PluginMethod public void signOut(PluginCall call) {
        GeuttunWidgets.prepareSignOut(getContext(), call.getString("uid"), call::resolve);
    }

    /**
     * Account deletion: signs the native Firebase session out only while it is still {@code uid} (check and sign-out in
     * one native call, src/contexts/AuthContext.tsx logoutAccount).
     */
    @PluginMethod public void signOutAccount(PluginCall call) {
        boolean signedOut = GeuttunWidgets.signOutNativeAccount(call.getString("uid"));
        call.resolve(new JSObject().put("signedOut", signedOut));
    }

    /** Account deletion, after the user agreed: clears this phone's data for the deleted account. */
    @PluginMethod public void forgetAccount(PluginCall call) {
        GeuttunWidgets.forgetAccount(getContext(), call.getString("uid"), cleared -> {
            call.resolve(new JSObject().put("cleared", cleared.booleanValue()));
            return kotlin.Unit.INSTANCE;
        });
    }

    /** The web screen found {@code uid} deleted on another device: stop this phone's uploads for it now. */
    @PluginMethod public void markAccountDeleted(PluginCall call) {
        GeuttunWidgets.markAccountDeleted(getContext(), call.getString("uid"), call.getString("email"));
        call.resolve();
    }

    /** Accounts this phone found deleted (a widget refresh or flush) that the user has not answered about yet. */
    @PluginMethod public void deletedAccounts(PluginCall call) {
        try {
            call.resolve(new JSObject().put("accounts", new com.getcapacitor.JSArray(GeuttunWidgets.deletedAccounts(getContext()))));
        } catch (org.json.JSONException error) {
            call.resolve(new JSObject().put("accounts", new com.getcapacitor.JSArray()));
        }
    }

    /** Unsent widget writes a 그뚠 reset held (never sent), per account. */
    @PluginMethod public void heldWork(PluginCall call) {
        try {
            call.resolve(new JSObject().put("accounts", new com.getcapacitor.JSArray(GeuttunWidgets.heldWork(getContext()))));
        } catch (org.json.JSONException error) {
            call.resolve(new JSObject().put("accounts", new com.getcapacitor.JSArray()));
        }
    }

    /** The 그뚠 question's [지우기]: clears the writes held for {@code uid}. */
    @PluginMethod public void clearHeldWork(PluginCall call) {
        Double upTo = call.getDouble("upTo");
        call.resolve(new JSObject().put("cleared", GeuttunWidgets.clearHeldWork(getContext(), call.getString("uid"),
            upTo == null ? null : upTo.longValue())));
    }

    private static boolean validCount(Integer done, Integer total) {
        return done != null && total != null && done >= 0 && done <= total;
    }

    @PluginMethod public void requestPin(PluginCall call) {
        AppWidgetManager manager = AppWidgetManager.getInstance(getContext());
        boolean supported = Build.VERSION.SDK_INT >= 26 && manager.isRequestPinAppWidgetSupported()
            && manager.requestPinAppWidget(new ComponentName(getContext(), TodayWidget.class), null, null);
        call.resolve(new JSObject().put("supported", supported));
    }
}
