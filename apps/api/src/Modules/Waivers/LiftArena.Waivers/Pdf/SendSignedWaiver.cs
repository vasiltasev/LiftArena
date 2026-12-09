using System.Text;
using LiftArena.Identity.Contracts;
using LiftArena.Notifications.Contracts;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Storage;
using LiftArena.Tenancy.Contracts;
using LiftArena.Waivers.Domain;
using LiftArena.Waivers.Features;
using LiftArena.Waivers.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LiftArena.Waivers.Pdf;

/// <summary>
/// Outbox handler: makes the signed waiver's PDF, stores it privately, and emails it to the member (#39). Runs after
/// the signature is saved, never inside the request; a redelivered event reuses the stored PDF and sends one email.
/// </summary>
internal sealed class SendSignedWaiver(WaiversDbContext db, ITenancyApi tenancy, IIdentityApi identity, IFileStorage files, IEmailService emails)
    : IDomainEventHandler<WaiverSigned>
{
    public async Task HandleAsync(WaiverSigned domainEvent, CancellationToken cancellationToken)
    {
        var signed = await db.Signatures.FirstOrDefaultAsync(s => s.Id == domainEvent.SignedWaiverId, cancellationToken);
        if (signed is null)
        {
            return;
        }

        var template = await db.Templates.AsNoTracking().SingleAsync(t => t.Id == signed.WaiverTemplateId, cancellationToken);
        var gym = (await tenancy.GetGymByIdAsync(signed.GymId, cancellationToken))!;
        var member = await tenancy.GetGymUserAsync(signed.GymId, signed.GymUserId, cancellationToken);
        var contact = member is null ? null : await identity.GetContactAsync(member.UserId, cancellationToken);
        var language = contact?.PreferredLanguage ?? gym.DefaultLanguage;

        byte[] pdf;
        if (signed.PdfBlob is { } existing && await files.ReadAsync(WaiverEndpoints.PdfContainer, existing, cancellationToken) is { } stored)
        {
            pdf = stored;
        }
        else
        {
            pdf = WaiverPdf.Generate(new WaiverPdfContent(
                gym.Name, template.Title, template.Body, template.Version, signed.SignedName, signed.SignedAt,
                TimeZoneInfo.FindSystemTimeZoneById(gym.DefaultTimeZone), signed.ContentHash,
                await SvgAsync(signed.SignatureBlob, cancellationToken), signed.GuardianName, await SvgAsync(signed.GuardianSignatureBlob, cancellationToken), language));
            var name = $"{signed.GymId}/{signed.Id}.pdf";
            await files.WriteAsync(WaiverEndpoints.PdfContainer, name, pdf, "application/pdf", cancellationToken);
            signed.AttachPdf(name);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (contact is null)
        {
            return; // account deleted in the meantime: the PDF is kept for the gym, nobody to email
        }

        await emails.SendAsync(
            new EmailRequest(
                contact.Email, contact.FirstName, language, signed.GymId, new SignedWaiverContent(template.Title, template.Version, signed.SignedAt),
                DedupeKey: $"waivers.signed:{signed.Id}", TimeZone: gym.DefaultTimeZone,
                Attachments: [new EmailAttachment($"{template.Title} v{template.Version}.pdf", "application/pdf", pdf)], RecipientUserId: contact.UserId),
            cancellationToken);
    }

    private async Task<string?> SvgAsync(string? blob, CancellationToken cancellationToken) =>
        blob is null || await files.ReadAsync(WaiverEndpoints.SignaturesContainer, blob, cancellationToken) is not { } bytes ? null : Encoding.UTF8.GetString(bytes);
}
