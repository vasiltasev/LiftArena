namespace LiftArena.Waivers.Domain;

/// <summary>
/// A neutral starting text for the wizard's waiver step (#39), in the gym's language. It is a placeholder for the gym
/// to adapt with its own adviser; the editor says plainly that it is not legal advice.
/// </summary>
internal static class StarterWaiver
{
    public static (string Title, string Body) For(string language, string gymName) => language == "mk"
        ? ("Изјава за прифаќање ризик и правила",
           $"""
            Со потпишување на оваа изјава потврдувам дека:

            1. Доброволно учествувам во тренинзите и активностите во {gymName} и сум свесен/свесна дека физичката активност носи ризик од повреда.
            2. Според моите сознанија, немам здравствена состојба што ми забранува вежбање. Доколку имам, се консултирав со лекар и ќе го известам персоналот.
            3. Ќе ги почитувам правилата на теретаната и упатствата на тренерите и персоналот, и ќе ја користам опремата правилно.
            4. Ќе го известам персоналот веднаш доколку се повредам или почувствувам здравствен проблем за време на тренинг.
            5. Теретаната не одговара за изгубени или украдени лични предмети.

            Ја прочитав оваа изјава, ја разбрав и ја потпишувам доброволно.
            """)
        : ("Assumption of risk and gym rules",
           $"""
            By signing this waiver I confirm that:

            1. I take part in training and activities at {gymName} voluntarily and understand that physical exercise carries a risk of injury.
            2. To my knowledge I have no medical condition that prevents me from exercising. If I do, I have consulted a doctor and will tell the staff.
            3. I will follow the gym's rules and the instructions of trainers and staff, and use the equipment properly.
            4. I will tell the staff straight away if I get injured or feel unwell during training.
            5. The gym is not responsible for lost or stolen personal belongings.

            I have read and understood this waiver and sign it voluntarily.
            """);
}
