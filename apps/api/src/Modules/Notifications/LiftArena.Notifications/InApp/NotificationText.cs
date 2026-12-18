namespace LiftArena.Notifications.InApp;

/// <summary>
/// Titles and bodies per notification type in English and Macedonian, with {placeholders}. Written once when the
/// notification is created, in the person's language (push and email reuse them).
/// </summary>
internal static class NotificationText
{
    private static readonly Dictionary<string, (string Title, string Body, string MkTitle, string MkBody)> Texts = new()
    {
        ["class_booked"] = ("Booked: {name}", "{when}. See you there!", "Резервирано: {name}", "{when}. Се гледаме!"),
        ["booking_cancelled"] = ("Booking cancelled: {name}", "{when}. {late}", "Резервацијата е откажана: {name}", "{when}. {late}"),
        ["waitlist_promoted"] = ("You're in: {name}", "A spot opened up for {when} and it's yours.", "Влеговте: {name}", "Се ослободи место за {when} и е ваше."),
        ["spot_open_to_claim"] = ("A spot is free: {name}", "{when}. The first to claim it gets it.", "Слободно место: {name}", "{when}. Го добива кој прв ќе го побара."),
        ["class_cancelled"] = ("Class cancelled: {name}", "{when}. {reason}Your class was given back.", "Часот е откажан: {name}", "{when}. {reason}Часот ви е вратен."),
        ["minimum_runs"] = ("{name} runs", "{when}: {booked} booked (minimum {minimum}).", "{name} се одржува", "{when}: {booked} резервирани (минимум {minimum})."),
        ["minimum_cancelled"] = ("{name} cancelled: too few people", "{when}: {booked} of {minimum} booked. Everyone was told.", "{name} е откажан: премалку луѓе", "{when}: {booked} од {minimum} резервирани. Сите се известени."),
        ["appointment_requested"] = ("New request: {name}", "{person} asks for {when}.", "Ново барање: {name}", "{person} бара термин {when}."),
        ["appointment_confirmed"] = ("Confirmed: {name}", "{when} with {person}.", "Потврдено: {name}", "{when} со {person}."),
        ["appointment_declined"] = ("Not possible: {name}", "{person} can't do {when}. Your session was given back.", "Не е можно: {name}", "{person} не може {when}. Терминот ви е вратен."),
        ["appointment_expired"] = ("No answer: {name}", "Your request for {when} wasn't answered in time. Your session was given back.", "Без одговор: {name}", "Барањето за {when} не беше одговорено навреме. Терминот ви е вратен."),
        ["appointment_cancelled"] = ("Cancelled: {name}", "{when}, cancelled by {person}.", "Откажано: {name}", "{when}, откажано од {person}."),
        ["member_blocked"] = ("Booking paused until {until}", "{count} booked classes were missed. Ask the front desk if this is a mistake.", "Резервациите се паузирани до {until}", "{count} пропуштени часови. Прашајте на рецепција ако е грешка."),
        ["trainer_change_member"] = ("New trainer from {until}", "{person} will be your trainer from {until}.", "Нов тренер од {until}", "{person} ќе ви биде тренер од {until}."),
        ["trainer_change_joining"] = ("New member from {until}", "{person} joins you from {until}.", "Нов член од {until}", "{person} ви се приклучува од {until}."),
        ["trainer_change_leaving"] = ("{person} moves on", "{person} moves to another trainer from {until}.", "{person} заминува", "{person} преминува кај друг тренер од {until}."),
        ["trainer_change_cancelled"] = ("Trainer change cancelled", "{person} stays with their trainer.", "Промената на тренер е откажана", "{person} останува кај својот тренер."),
        ["trainer_reassigned_member"] = ("Your trainer changed", "{person} is your trainer from today.", "Тренерот ви е сменет", "{person} ви е тренер од денес."),
        ["trainer_reassigned_trainer"] = ("New member: {person}", "{person} is assigned to you from today.", "Нов член: {person}", "{person} ви е доделен од денес."),
        ["message_received"] = ("{person}", "{text}", "{person}", "{text}"),
        ["low_stock"] = ("Low stock: {product}", "{count} left at {location}.", "Малку залиха: {product}", "Останати {count} во {location}."),
        ["class_starting_soon"] = ("Starts soon: {name}", "{when}. See you there!", "Наскоро почнува: {name}", "{when}. Се гледаме!"),
        ["appointment_starting_soon"] = ("Starts soon: {name}", "{when} with {person}.", "Наскоро почнува: {name}", "{when} со {person}."),
        ["payment_failed"] = ("Payment failed: {plan}", "We couldn't charge your card. Update it in the app; you can still train until the grace period ends.", "Плаќањето не успеа: {plan}", "Не успеавме да ја наплатиме картичката. Ажурирајте ја во апликацијата; може да тренирате до крајот на грејс периодот."),
        ["membership_expiring"] = ("{plan} ends on {until}", "Renew at the front desk to keep training without a break.", "{plan} истекува на {until}", "Обновете на рецепција за да тренирате без прекин."),
        ["grace_period_ending"] = ("Last day to pay: {plan}", "From {until} you can't check in until the payment goes through.", "Последен ден за плаќање: {plan}", "Од {until} не може да се пријавите додека плаќањето не помине."),
        ["platform_payment_failed"] = ("LiftArena payment failed", "We couldn't charge the card for {gym}'s subscription. Update it under Settings → Subscription to keep everything running.", "Плаќањето за LiftArena не успеа", "Не успеавме да ја наплатиме картичката за претплатата на {gym}. Ажурирајте ја во Поставки → Претплата."),
    };

    public static (string Title, string Body) Render(string type, string language, IReadOnlyDictionary<string, string> values)
    {
        var (title, body, mkTitle, mkBody) = Texts[type];
        var mk = language == "mk";
        return (Fill(mk ? mkTitle : title, values), Fill(mk ? mkBody : body, values));
    }

    public static bool Has(string type) => Texts.ContainsKey(type);

    private static string Fill(string text, IReadOnlyDictionary<string, string> values)
    {
        foreach (var (key, value) in values)
        {
            text = text.Replace("{" + key + "}", value, StringComparison.Ordinal);
        }

        return text.Trim();
    }
}
