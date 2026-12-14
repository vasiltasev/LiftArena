using LiftArena.SharedKernel.Domain;

namespace LiftArena.Billing.Domain;

/// <summary>Error codes of the Billing module. The apps translate them (packages/shared translations).</summary>
internal static class BillingErrors
{
    public static readonly Error ServiceNotFound = Error.NotFound("billing.service_not_found", "No such service at this gym.");

    public static readonly Error PlanNotFound = Error.NotFound("billing.plan_not_found", "No such offer at this gym.");

    /// <summary>Archiving a service that an active offer still includes: archive or change those offers first.</summary>
    public static readonly Error ServiceInUse =
        Error.Conflict("billing.service_in_use", "Active offers include this service. Archive or change them first.");

    /// <summary>Archiving a service that an active class type or space uses (#120): archive or change those first.</summary>
    public static readonly Error ServiceInSchedule =
        Error.Conflict("billing.service_in_schedule", "Class types or spaces use this service. Archive or change them first.");

    public static readonly Error CatalogNotEmpty =
        Error.Conflict("billing.catalog_not_empty", "The starter template is only for a gym without services.");

    public static readonly Error MemberPlanNotFound = Error.NotFound("billing.member_plan_not_found", "No such plan.");

    public static readonly Error MemberNotFound = Error.NotFound("tenancy.member_not_found", "No such member at this gym.");

    public static readonly Error MemberSuspended = Error.Conflict("billing.member_suspended", "This member is suspended. Reinstate them first.");

    /// <summary>The same offer is already running for this member: renew it instead of selling it again.</summary>
    public static readonly Error CardPaymentsUnavailable =
        Error.Conflict("billing.card_payments_unavailable", "This gym doesn't take card payments yet. Pay at the reception.");

    public static readonly Error AlreadyHavePlan =
        Error.Conflict("billing.already_have_plan", "You already have this offer.");

    public static readonly Error PromoInvalid = Error.Validation("billing.promo_invalid", "This promo code isn't valid for this offer.");

    public static readonly Error PromoUsedUp = Error.Conflict("billing.promo_used_up", "This promo code has been used up.");

    public static readonly Error PromoAlreadyUsed = Error.Conflict("billing.promo_already_used", "You've already used this promo code.");

    public static readonly Error PromoCodeTaken = Error.Conflict("billing.promo_code_taken", "This gym already has a promo code with that name.");

    public static readonly Error PromoCodeNotFound = Error.NotFound("billing.promo_code_not_found", "No such promo code.");

    public static readonly Error PlanAlreadyActive = Error.Conflict("billing.plan_already_active", "This member already has this offer. Renew it instead.");

    /// <summary>Only recurring plans paid at the desk are renewed by hand; one-time offers are sold again.</summary>
    public static readonly Error CantRenew = Error.Conflict("billing.cant_renew", "This plan can't be renewed at the desk. Sell the offer again.");

    /// <summary>Cancel / undo: only running recurring plans (a pass simply runs out).</summary>
    public static readonly Error CantCancel = Error.Conflict("billing.cant_cancel", "This plan can't be cancelled.");

    public static readonly Error CommitmentNotOver =
        Error.Conflict("billing.commitment_not_over", "This plan has a minimum commitment that isn't over yet. Ask the gym.");

    public static readonly Error NotCancelling = Error.Conflict("billing.not_cancelling", "This plan isn't set to end.");

    public static readonly Error NoCommitment = Error.Conflict("billing.no_commitment", "This plan has no commitment left to override.");

    public static readonly Error CantFreeze = Error.Conflict("billing.cant_freeze", "This plan can't be frozen.");

    public static readonly Error FreezeExists = Error.Conflict("billing.freeze_exists", "This plan already has a freeze. Remove it first.");

    public static readonly Error FreezeLimit = Error.Conflict("billing.freeze_limit", "Not enough freeze days left this membership year.");

    public static readonly Error FreezeNotFound = Error.NotFound("billing.freeze_not_found", "No such freeze, or it has already ended.");

    public static readonly Error NoCardPlan = Error.Conflict("billing.no_card_plan", "You have no plan paid by card at this gym.");

    public static readonly Error PaymentNotFound = Error.NotFound("billing.payment_not_found", "No such payment.");

    public static readonly Error CantRefund = Error.Conflict("billing.cant_refund", "This payment has nothing left to refund.");

    public static readonly Error NoTrainerOnPlan = Error.Conflict("billing.no_trainer_on_plan", "This membership has no trainer to change.");

    public static readonly Error PlanNotRenewing = Error.Conflict("billing.plan_not_renewing", "This membership won't renew, so there's no renewal to change the trainer at.");

    public static readonly Error TrainerChangePending = Error.Conflict("billing.trainer_change_pending", "A trainer change is already planned. Cancel it first to choose someone else.");

    public static readonly Error NoTrainerChange = Error.Conflict("billing.no_trainer_change", "There's no planned trainer change to cancel.");

    public static readonly Error SameTrainer = Error.Conflict("billing.same_trainer", "That's already the trainer.");

    public static readonly Error TrainerFull = Error.Conflict("billing.trainer_full", "This trainer has no room for new members. Choose another one.");

    /// <summary>Stripe refused the request or couldn't be reached (logged with Stripe's message).</summary>
    public static readonly Error StripeError = Error.Failure("billing.stripe_error", "Stripe didn't accept the request. Try again in a moment.");

    public static readonly Error PlatformCardsUnavailable =
        Error.Conflict("billing.platform_cards_unavailable", "Card payments to LiftArena aren't set up on this server. Contact LiftArena to pay by bank transfer.");

    public static readonly Error PlatformPlanNotFound = Error.NotFound("billing.platform_plan_not_found", "No such LiftArena plan.");

    public static readonly Error PlatformAlreadySubscribed =
        Error.Conflict("billing.platform_already_subscribed", "This gym already pays by card. Change the plan in the billing portal.");

    public static readonly Error PlatformNoCustomer = Error.Conflict("billing.platform_no_customer", "Choose a plan first.");

    public static readonly Error PlatformGymNotFound = Error.NotFound("billing.platform_gym_not_found", "No such gym.");

    public static readonly Error PlatformPaidUntilInvalid = Error.Validation("billing.platform_paid_until_invalid", "The paid-until day can't be in the past.");

    public const string TrainerRequired = "billing.trainer_required";
    public const string TrainerInvalid = "billing.trainer_invalid";
    public const string MethodInvalid = "billing.method_invalid";
    public const string StartInvalid = "billing.start_invalid";
    public const string KindInvalid = "billing.kind_invalid";
    public const string DurationInvalid = "billing.duration_invalid";
    public const string PriceInvalid = "billing.price_invalid";
    public const string CurrencyInvalid = "billing.currency_invalid";
    public const string IntervalRequired = "billing.interval_required";
    public const string ValidityInvalid = "billing.validity_invalid";
    public const string EntitlementsRequired = "billing.entitlements_required";
    public const string EntitlementInvalid = "billing.entitlement_invalid";
    public const string ServiceInvalid = "billing.service_invalid";
    public const string LocationsRequired = "billing.locations_required";
    public const string LocationInvalid = "billing.location_invalid";
    public const string CommitmentInvalid = "billing.commitment_invalid";
    public const string FreezeInvalid = "billing.freeze_invalid";
    public const string FreezeDatesInvalid = "billing.freeze_dates_invalid";
    public const string RefundAmountInvalid = "billing.refund_amount_invalid";
    public const string ReasonRequired = "billing.reason_required";
    public const string ReasonTooLong = "billing.reason_too_long";
}
