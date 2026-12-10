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
}
