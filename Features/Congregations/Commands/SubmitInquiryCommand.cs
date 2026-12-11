#nullable enable
using System;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Extensions.Logging;
using CACI_Life.Core.Domain.Congregations;
using CACI_Life.Features.Email;

namespace CACI_Life.Features.Congregations.Commands;

public sealed class InquiryForm
{
    [Required(ErrorMessage = "Please enter your full name."), StringLength(150)]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please enter your email."), EmailAddress(ErrorMessage = "Please enter a valid email."), StringLength(250)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please enter a phone number."), StringLength(50)]
    public string Phone { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please enter your city."), StringLength(100)]
    public string City { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please enter your state."), StringLength(50)]
    public string State { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please share a little of your spiritual background."), StringLength(4000)]
    public string SpiritualBackground { get; set; } = string.Empty;

    [Required, StringLength(50)]
    public string PreferredContact { get; set; } = "Phone";

    [StringLength(250)]
    public string? SourceScreen { get; set; }

    /// <summary>Stealth off-screen fields &amp; timing token; never stored.</summary>
    public string? CompanyFax { get; set; }
    public string? MiddleInitial { get; set; }
    public long FormLoadedUtcTicks { get; set; }
}

public sealed class SubmitInquiryCommand(
    IDbConnectionFactory connectionFactory,
    ICongregationService congregationService,
    IEmailService emailService,
    ILogger<SubmitInquiryCommand> logger)
{
    public async Task<int?> ExecuteAsync(InquiryForm form, CancellationToken cancellationToken = default)
    {
        try
        {
            var profile = await congregationService.GetCurrentAsync(cancellationToken);
            int? churchId = profile.Id > 0 ? profile.Id : null;
            var sourceScreen = string.IsNullOrWhiteSpace(form.SourceScreen)
                ? $"Congregation /{profile.UrlSlug}"
                : form.SourceScreen.Trim();

            await using var connection = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);

            var parameters = new DynamicParameters();
            parameters.Add("@FullName", form.FullName.Trim(), DbType.String, size: 150);
            parameters.Add("@Email", form.Email.Trim(), DbType.String, size: 250);
            parameters.Add("@Phone", form.Phone.Trim(), DbType.String, size: 50);
            parameters.Add("@City", form.City.Trim(), DbType.String, size: 100);
            parameters.Add("@State", form.State.Trim(), DbType.String, size: 50);
            parameters.Add("@SpiritualBackground", form.SpiritualBackground.Trim(), DbType.String, size: -1);
            parameters.Add("@PreferredContact", form.PreferredContact, DbType.String, size: 50);
            parameters.Add("@SourceScreen", sourceScreen, DbType.String, size: 250);
            parameters.Add("@ChurchId", churchId, DbType.Int32);
            parameters.Add("@NewId", dbType: DbType.Int32, direction: ParameterDirection.Output);

            await connection.ExecuteAsync(new CommandDefinition(
                "[CACI].[usp_InsertFellowshipInquiry]",
                parameters,
                commandType: CommandType.StoredProcedure,
                cancellationToken: cancellationToken));

            var id = parameters.Get<int>("@NewId");
            logger.LogInformation("Fellowship inquiry {InquiryId} recorded in [CACI].[FellowshipInquiries] for Church {ChurchId}.", id, churchId);

            // If this came from a congregation site with a ContactEmail configured, notify that congregation
            if (churchId.HasValue && !string.IsNullOrWhiteSpace(profile.ContactEmail))
            {
                try
                {
                    var subject = $"New Fellowship Inquiry for {profile.CongregationName}";
                    var details = $@"
                        <p><strong>Congregation:</strong> {profile.CongregationName}</p>
                        <p><strong>Name:</strong> {form.FullName.Trim()}</p>
                        <p><strong>Email:</strong> <a href='mailto:{form.Email.Trim()}'>{form.Email.Trim()}</a></p>
                        <p><strong>Phone:</strong> {form.Phone.Trim()}</p>
                        <p><strong>Location:</strong> {form.City.Trim()}, {form.State.Trim()}</p>
                        <p><strong>Preferred Contact:</strong> {form.PreferredContact}</p>
                        <p><strong>Source:</strong> {sourceScreen}</p>
                        <p><strong>Spiritual Background / Message:</strong></p>
                        <blockquote style='border-left: 3px solid #174477; padding-left: 10px; color: #555;'>
                            {form.SpiritualBackground.Trim().Replace("\n", "<br>")}
                        </blockquote>";

                    var congregationBody = EmailTemplates.GetAdminNotificationBody(subject, details);
                    await emailService.SendEmailAsync(profile.ContactEmail.Trim(), subject, congregationBody);
                }
                catch (Exception emailEx)
                {
                    logger.LogWarning(emailEx, "Inquiry {InquiryId} saved to DB, but email to {ContactEmail} failed.", id, profile.ContactEmail);
                }
            }

            return id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "[CACI].[usp_InsertFellowshipInquiry] failed.");
            return null;
        }
    }
}
