using LegionHub.Core;

namespace LegionHub.Api;

// The app itself: what it is running as, its settings, start with Windows, restart as admin (main.js).
static class AppApi
{
    public static void Register()
    {
        Api.Sync("app.info", _ => new { admin = App.IsAdmin, version = App.Version, settings = Settings.All, autostart = Autostart.On });
        Api.Sync("app.saveSettings", a => { var s = Settings.Save(a.Raw); App.SettingsChanged(); return s; });
        Api.Sync("app.setAutostart", a => { Autostart.Set(a.Truthy("on")); return true; });
        Api.On("app.relaunchAdmin", async _ => { await App.RelaunchAdmin(); return true; });
    }
}
