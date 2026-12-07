namespace LiftArena.Notifications.Email;

/// <summary>
/// Marker for the email texts: <c>IStringLocalizer&lt;EmailText&gt;</c> reads EmailText.resx (English, the fallback) and
/// EmailText.mk.resx (Macedonian) for the current UI culture. A test keeps both files' keys in step.
/// </summary>
internal sealed class EmailText;
