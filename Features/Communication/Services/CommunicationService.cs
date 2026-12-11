#nullable enable
using System;
using System.Data;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Extensions.Logging;
using CACI_Life.Core.Domain.Congregations;

namespace CACI_Life.Features.Communication.Services;

public class ContactSubmission
{
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string RequestType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? SourceScreen { get; set; }
}

public class BibleStudySubmission
{
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? CityState { get; set; }
    public string? Interest { get; set; }
    public string? AboutYou { get; set; }
    public string? Source { get; set; }
}

public interface ICommunicationService
{
    Task SubmitContactAsync(ContactSubmission request);
    Task SubmitBibleStudyAsync(BibleStudySubmission request);
}

public class CommunicationService : ICommunicationService
{
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly ILogger<CommunicationService> _logger;

    public CommunicationService(
        IDbConnectionFactory connectionFactory,
        ILogger<CommunicationService> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task SubmitContactAsync(ContactSubmission request)
    {
        try
        {
            var bodySummary = string.IsNullOrWhiteSpace(request.Subject)
                ? $"[{request.RequestType}] {request.Message}"
                : $"[{request.RequestType}] Subject: {request.Subject}\n\n{request.Message}";

            await InsertUnassignedInquiryAsync(
                fullName: request.Name,
                email: request.Email,
                phone: string.Empty,
                city: string.Empty,
                state: string.Empty,
                background: bodySummary.Trim(),
                preferredContact: "Email",
                sourceScreen: string.IsNullOrWhiteSpace(request.SourceScreen) ? "CACI.Life /contact" : request.SourceScreen);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing contact submission for {Email}", request.Email);
            throw;
        }
    }

    public async Task SubmitBibleStudyAsync(BibleStudySubmission request)
    {
        try
        {
            var (city, state) = ParseCityState(request.CityState);
            var background = $"[Bible Study Request] Interest: {request.Interest ?? "General"}\n\n{request.AboutYou ?? string.Empty}".Trim();
            var sourceScreen = string.IsNullOrWhiteSpace(request.Source)
                ? "CACI.Life /request-bible-study"
                : $"CACI.Life /request-bible-study ({request.Source})";

            await InsertUnassignedInquiryAsync(
                fullName: request.Name,
                email: request.Email,
                phone: string.Empty,
                city: city,
                state: state,
                background: background,
                preferredContact: "Email",
                sourceScreen: sourceScreen);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing Bible study submission for {Email}", request.Email);
            throw;
        }
    }

    private async Task InsertUnassignedInquiryAsync(
        string fullName,
        string email,
        string phone,
        string city,
        string state,
        string background,
        string preferredContact,
        string? sourceScreen)
    {
        await using var connection = await _connectionFactory.CreateOpenConnectionAsync();

        var parameters = new DynamicParameters();
        parameters.Add("@FullName", fullName.Trim(), DbType.String, size: 150);
        parameters.Add("@Email", email.Trim(), DbType.String, size: 250);
        parameters.Add("@Phone", phone.Trim(), DbType.String, size: 50);
        parameters.Add("@City", city.Trim(), DbType.String, size: 100);
        parameters.Add("@State", state.Trim(), DbType.String, size: 50);
        parameters.Add("@SpiritualBackground", background, DbType.String, size: -1);
        parameters.Add("@PreferredContact", preferredContact, DbType.String, size: 50);
        parameters.Add("@SourceScreen", string.IsNullOrWhiteSpace(sourceScreen) ? null : sourceScreen.Trim(), DbType.String, size: 250);
        parameters.Add("@ChurchId", null, DbType.Int32);
        parameters.Add("@NewId", dbType: DbType.Int32, direction: ParameterDirection.Output);

        await connection.ExecuteAsync(
            "[CACI].[usp_InsertFellowshipInquiry]",
            parameters,
            commandType: CommandType.StoredProcedure);

        var newId = parameters.Get<int>("@NewId");
        _logger.LogInformation("Unassigned contact inquiry {InquiryId} stored in [CACI].[FellowshipInquiries] from {Source}.",
            newId, sourceScreen ?? "CACI.Life");
    }

    private static (string City, string State) ParseCityState(string? cityState)
    {
        if (string.IsNullOrWhiteSpace(cityState))
            return (string.Empty, string.Empty);

        var parts = cityState.Split(',', 2, StringSplitOptions.TrimEntries);
        return parts.Length == 2
            ? (parts[0], parts[1])
            : (parts[0], string.Empty);
    }
}
