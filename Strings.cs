using System.Globalization;

namespace ClaudeLimits;

/// <summary>
/// UI text in the Windows display language. English is the fallback; `--lang xx` overrides it.
/// Dates, times and percentages always follow the culture, so "%7" in Turkish and "7%" in English.
/// </summary>
public static class Strings
{
    public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;
    static Dictionary<string, string>? _t; // picked on first use: the tables below are initialized after this line

    public static void Override(string? lang)
    {
        if (string.IsNullOrWhiteSpace(lang)) return;
        try { Culture = CultureInfo.GetCultureInfo(lang); _t = null; }
        catch (CultureNotFoundException) { }
    }

    public static string Get(string key) => (_t ??= Pick(Culture)).TryGetValue(key, out var v) ? v : En[key];
    public static string F(string key, params object[] args) => string.Format(Culture, Get(key), args);

    public static string Percent(int p) => (p / 100.0).ToString("P0", Culture);

    public static string Reset(DateTimeOffset at)
    {
        var local = at.ToLocalTime().AddSeconds(30); // the server sends 12:59:59.5 for 13:00
        local = local.AddSeconds(-local.Second);
        var time = local.ToString("t", Culture);
        var today = DateTime.Now.Date;
        if (local.Date == today) return F("ResetsToday", time);
        if (local.Date == today.AddDays(1) && local.Hour >= 6) return F("ResetsTomorrow", time);
        return F("ResetsOn", local.ToString("ddd", Culture), time);
    }

    static Dictionary<string, string> Pick(CultureInfo c)
    {
        for (var x = c; !string.IsNullOrEmpty(x.Name); x = x.Parent)
            if (All.TryGetValue(x.Name, out var d)) return d;
        return En;
    }

    static readonly Dictionary<string, string> En = new()
    {
        ["AppName"] = "Claude usage limits",
        ["Title"] = "Your usage limits",
        ["TitlePlan"] = "Your usage limits · {0}",
        ["SeeAll"] = "See all",
        ["Session"] = "5-hour limit",
        ["Weekly"] = "Weekly · all models",
        ["WeeklyScoped"] = "Weekly · {0}",
        ["Other"] = "other",
        ["ResetsToday"] = "Resets today {0}",
        ["ResetsTomorrow"] = "Resets tomorrow {0}",
        ["ResetsOn"] = "Resets {0} {1}",
        ["Loading"] = "Loading…",
        ["Refreshing"] = "Refreshing…",
        ["Updated"] = "Updated {0}",
        ["Stale"] = "Couldn't refresh · last data {0}",
        ["Offline"] = "Couldn't connect. Refresh to try again.",
        ["RateLimited"] = "Rate limited by Claude · last data {0}",
        ["RateLimitedNoData"] = "Claude is rate limiting requests. Trying again in a few minutes.",
        ["TipRateLimited"] = "rate limited",
        ["NotSignedIn"] = "Not signed in to Claude Code. Run claude in a terminal and sign in.",
        ["Expired"] = "Your Claude Code sign-in has expired. Open claude and run /login.",
        ["Refresh"] = "Refresh",
        ["OpenWeb"] = "Open usage on claude.ai",
        ["Startup"] = "Start with Windows",
        ["Quit"] = "Quit",
        ["TipNotSignedIn"] = "not signed in",
        ["TipExpired"] = "sign-in expired",
        ["TipOffline"] = "couldn't connect",
        ["Short5h"] = "5h",
        ["ShortWeekly"] = "Weekly",
    };

    static readonly Dictionary<string, Dictionary<string, string>> All = new()
    {
        ["en"] = En,
        ["tr"] = new()
        {
            ["AppName"] = "Claude kullanım limitleri",
            ["Title"] = "Kullanım limitlerin",
            ["TitlePlan"] = "Kullanım limitlerin · {0}",
            ["SeeAll"] = "Tümünü gör",
            ["Session"] = "5 saatlik limit",
            ["Weekly"] = "Haftalık · tüm modeller",
            ["WeeklyScoped"] = "Haftalık · {0}",
            ["Other"] = "diğer",
            ["ResetsToday"] = "Sıfırlanma bugün {0}",
            ["ResetsTomorrow"] = "Sıfırlanma yarın {0}",
            ["ResetsOn"] = "Sıfırlanma {0} {1}",
            ["Loading"] = "Yükleniyor…",
            ["Refreshing"] = "Güncelleniyor…",
            ["Updated"] = "Güncellendi {0}",
            ["Stale"] = "Güncellenemedi · son veri {0}",
            ["Offline"] = "Bağlanılamadı. Yeniden denemek için yenile.",
            ["RateLimited"] = "Claude istek sınırına takıldı · son veri {0}",
            ["RateLimitedNoData"] = "Claude istekleri sınırlıyor. Birkaç dakika içinde yeniden denenecek.",
            ["TipRateLimited"] = "istek sınırı",
            ["NotSignedIn"] = "Claude Code'da oturum açık değil. Terminalde claude çalıştırıp giriş yap.",
            ["Expired"] = "Claude Code oturumu sona ermiş. claude'u açıp /login yap.",
            ["Refresh"] = "Yenile",
            ["OpenWeb"] = "Kullanımı claude.ai'de aç",
            ["Startup"] = "Windows ile başlat",
            ["Quit"] = "Çıkış",
            ["TipNotSignedIn"] = "oturum açık değil",
            ["TipExpired"] = "oturum sona ermiş",
            ["TipOffline"] = "bağlanılamadı",
            ["Short5h"] = "5 saat",
            ["ShortWeekly"] = "Haftalık",
        },
        ["de"] = new()
        {
            ["AppName"] = "Claude-Nutzungslimits",
            ["Title"] = "Deine Nutzungslimits",
            ["TitlePlan"] = "Deine Nutzungslimits · {0}",
            ["SeeAll"] = "Alle anzeigen",
            ["Session"] = "5-Stunden-Limit",
            ["Weekly"] = "Wöchentlich · alle Modelle",
            ["WeeklyScoped"] = "Wöchentlich · {0}",
            ["Other"] = "andere",
            ["ResetsToday"] = "Zurückgesetzt heute {0}",
            ["ResetsTomorrow"] = "Zurückgesetzt morgen {0}",
            ["ResetsOn"] = "Zurückgesetzt {0} {1}",
            ["Loading"] = "Wird geladen…",
            ["Refreshing"] = "Wird aktualisiert…",
            ["Updated"] = "Aktualisiert {0}",
            ["Stale"] = "Aktualisierung fehlgeschlagen · Stand {0}",
            ["Offline"] = "Keine Verbindung. Zum erneuten Versuch aktualisieren.",
            ["RateLimited"] = "Von Claude gedrosselt · Stand {0}",
            ["RateLimitedNoData"] = "Claude drosselt Anfragen. Neuer Versuch in ein paar Minuten.",
            ["TipRateLimited"] = "gedrosselt",
            ["NotSignedIn"] = "Nicht bei Claude Code angemeldet. Führe claude in einem Terminal aus und melde dich an.",
            ["Expired"] = "Deine Claude-Code-Anmeldung ist abgelaufen. Öffne claude und führe /login aus.",
            ["Refresh"] = "Aktualisieren",
            ["OpenWeb"] = "Nutzung auf claude.ai öffnen",
            ["Startup"] = "Mit Windows starten",
            ["Quit"] = "Beenden",
            ["TipNotSignedIn"] = "nicht angemeldet",
            ["TipExpired"] = "Anmeldung abgelaufen",
            ["TipOffline"] = "keine Verbindung",
            ["Short5h"] = "5 Std.",
            ["ShortWeekly"] = "Wöchentlich",
        },
        ["es"] = new()
        {
            ["AppName"] = "Límites de uso de Claude",
            ["Title"] = "Tus límites de uso",
            ["TitlePlan"] = "Tus límites de uso · {0}",
            ["SeeAll"] = "Ver todo",
            ["Session"] = "Límite de 5 horas",
            ["Weekly"] = "Semanal · todos los modelos",
            ["WeeklyScoped"] = "Semanal · {0}",
            ["Other"] = "otros",
            ["ResetsToday"] = "Se restablece hoy {0}",
            ["ResetsTomorrow"] = "Se restablece mañana {0}",
            ["ResetsOn"] = "Se restablece {0} {1}",
            ["Loading"] = "Cargando…",
            ["Refreshing"] = "Actualizando…",
            ["Updated"] = "Actualizado {0}",
            ["Stale"] = "No se pudo actualizar · últimos datos {0}",
            ["Offline"] = "No se pudo conectar. Actualiza para reintentar.",
            ["RateLimited"] = "Claude limita las solicitudes · últimos datos {0}",
            ["RateLimitedNoData"] = "Claude está limitando las solicitudes. Se reintentará en unos minutos.",
            ["TipRateLimited"] = "limitado",
            ["NotSignedIn"] = "No has iniciado sesión en Claude Code. Ejecuta claude en una terminal e inicia sesión.",
            ["Expired"] = "Tu sesión de Claude Code ha caducado. Abre claude y ejecuta /login.",
            ["Refresh"] = "Actualizar",
            ["OpenWeb"] = "Abrir uso en claude.ai",
            ["Startup"] = "Iniciar con Windows",
            ["Quit"] = "Salir",
            ["TipNotSignedIn"] = "sin sesión",
            ["TipExpired"] = "sesión caducada",
            ["TipOffline"] = "sin conexión",
            ["Short5h"] = "5 h",
            ["ShortWeekly"] = "Semanal",
        },
        ["fr"] = new()
        {
            ["AppName"] = "Limites d'utilisation de Claude",
            ["Title"] = "Vos limites d'utilisation",
            ["TitlePlan"] = "Vos limites d'utilisation · {0}",
            ["SeeAll"] = "Tout voir",
            ["Session"] = "Limite de 5 heures",
            ["Weekly"] = "Hebdomadaire · tous les modèles",
            ["WeeklyScoped"] = "Hebdomadaire · {0}",
            ["Other"] = "autres",
            ["ResetsToday"] = "Réinitialisation aujourd'hui {0}",
            ["ResetsTomorrow"] = "Réinitialisation demain {0}",
            ["ResetsOn"] = "Réinitialisation {0} {1}",
            ["Loading"] = "Chargement…",
            ["Refreshing"] = "Actualisation…",
            ["Updated"] = "Mis à jour {0}",
            ["Stale"] = "Échec de l'actualisation · données de {0}",
            ["Offline"] = "Connexion impossible. Actualisez pour réessayer.",
            ["RateLimited"] = "Requêtes limitées par Claude · données de {0}",
            ["RateLimitedNoData"] = "Claude limite les requêtes. Nouvel essai dans quelques minutes.",
            ["TipRateLimited"] = "limité",
            ["NotSignedIn"] = "Vous n'êtes pas connecté à Claude Code. Lancez claude dans un terminal et connectez-vous.",
            ["Expired"] = "Votre session Claude Code a expiré. Ouvrez claude et lancez /login.",
            ["Refresh"] = "Actualiser",
            ["OpenWeb"] = "Ouvrir l'utilisation sur claude.ai",
            ["Startup"] = "Lancer avec Windows",
            ["Quit"] = "Quitter",
            ["TipNotSignedIn"] = "non connecté",
            ["TipExpired"] = "session expirée",
            ["TipOffline"] = "connexion impossible",
            ["Short5h"] = "5 h",
            ["ShortWeekly"] = "Hebdo",
        },
        ["ja"] = new()
        {
            ["AppName"] = "Claude 使用量の上限",
            ["Title"] = "使用量の上限",
            ["TitlePlan"] = "使用量の上限 · {0}",
            ["SeeAll"] = "すべて表示",
            ["Session"] = "5 時間の上限",
            ["Weekly"] = "週間 · すべてのモデル",
            ["WeeklyScoped"] = "週間 · {0}",
            ["Other"] = "その他",
            ["ResetsToday"] = "今日 {0} にリセット",
            ["ResetsTomorrow"] = "明日 {0} にリセット",
            ["ResetsOn"] = "{0} {1} にリセット",
            ["Loading"] = "読み込み中…",
            ["Refreshing"] = "更新中…",
            ["Updated"] = "{0} に更新",
            ["Stale"] = "更新できませんでした · 最終データ {0}",
            ["Offline"] = "接続できませんでした。更新して再試行してください。",
            ["RateLimited"] = "Claude によりレート制限中 · 最終データ {0}",
            ["RateLimitedNoData"] = "Claude がリクエストを制限しています。数分後に再試行します。",
            ["TipRateLimited"] = "レート制限中",
            ["NotSignedIn"] = "Claude Code にサインインしていません。ターミナルで claude を実行してサインインしてください。",
            ["Expired"] = "Claude Code のサインインの有効期限が切れました。claude を開いて /login を実行してください。",
            ["Refresh"] = "更新",
            ["OpenWeb"] = "claude.ai で使用量を開く",
            ["Startup"] = "Windows の起動時に開始",
            ["Quit"] = "終了",
            ["TipNotSignedIn"] = "未サインイン",
            ["TipExpired"] = "サインイン期限切れ",
            ["TipOffline"] = "接続できません",
            ["Short5h"] = "5 時間",
            ["ShortWeekly"] = "週間",
        },
    };
}
