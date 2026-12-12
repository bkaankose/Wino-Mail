#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.Organizations;
using Wino.Core.Domain.Models.PushRelay;
using Wino.Core.Domain.Models.Voice;
using Wino.Mail.Api.Contracts.Ai;
using Wino.Mail.Api.Contracts.Auth;
using Wino.Mail.Api.Contracts.Billing;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Api.Contracts.Store;
using Wino.Mail.Api.Contracts.Users;
using Wino.Mail.Api.Contracts.Assistant;
using Wino.Mail.Contracts.Intelligence;
using Wino.Mail.Contracts.Content;
using Wino.Mail.Contracts.Envelope;

namespace Wino.Services;

/// <summary>
/// HTTP client for the Wino Account API.
/// Transport failures, timeouts and non-API responses (for example a gateway HTML page) surface as
/// <see cref="WinoAccountApiException"/> with <see cref="WinoAccountClientErrorCodes.ServiceUnavailable"/> or
/// <see cref="WinoAccountClientErrorCodes.InvalidServiceResponse"/>. Envelope-returning methods report the same
/// codes as failed envelopes instead of throwing.
/// </summary>
public sealed class WinoAccountApiClient : IWinoAccountApiClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly IDatabaseService _databaseService;
    private readonly IAccountCredentialPersistence _credentialPersistence;
    private readonly IContentEnvelopeEncryptor _contentEnvelopeEncryptor;
    private readonly ITranslationService? _translationService;
    private readonly IWinoAccountSessionService _sessions;
    private readonly bool _ownsHttpClient;
    private readonly ILogger _logger = Log.ForContext<WinoAccountApiClient>();
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(10);

    // private const string ApiUrl = "https://localhost:7204/";
    private const string ApiUrl = "https://api.winomail.app/";

    public WinoAccountApiClient(
        IDatabaseService databaseService,
        IAccountCredentialPersistence credentialPersistence,
        IWinoAccountSessionService sessionService,
        HttpClient? httpClient = null,
        IContentEnvelopeEncryptor? contentEnvelopeEncryptor = null,
        ITranslationService? translationService = null)
    {
        _databaseService = databaseService;
        _credentialPersistence = credentialPersistence;
        _sessions = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _contentEnvelopeEncryptor = contentEnvelopeEncryptor ??
            new PemContentEnvelopeEncryptor(EmbeddedIntelligencePublicKeyProvider.Load());
        _translationService = translationService;

        if (httpClient != null)
        {
            _httpClient = httpClient;
            ConfigureHttpVersion(_httpClient);
            return;
        }

        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = ValidateCertificate,
            AutomaticDecompression = DecompressionMethods.Brotli | DecompressionMethods.GZip | DecompressionMethods.Deflate,
        };

        _httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(ResolveApiUrl())
        };
        ConfigureHttpVersion(_httpClient);

        _ownsHttpClient = true;
    }

    private static void ConfigureHttpVersion(HttpClient client)
    {
        client.Timeout = RequestTimeout;

        // TODO: Azure Support HTTPS 2.0
        //client.DefaultRequestVersion = HttpVersion.Version20;
        //client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
    }

    public Task<WinoAccountApiResult<AuthResultDto>> RegisterAsync(string email, string password, CancellationToken cancellationToken = default)
        => SendAuthRequestAsync("api/v1/auth/register", new RegisterRequest(email, password), WinoAccountApiJsonContext.Default.RegisterRequest, cancellationToken);

    public Task<WinoAccountApiResult<AuthResultDto>> RegisterWithProfileAsync(string email, string password, string? displayName, CancellationToken cancellationToken = default)
        => SendAuthRequestAsync("api/v1/auth/register", new RegisterRequest(email, password, displayName), WinoAccountApiJsonContext.Default.RegisterRequest, cancellationToken);

    public Task<WinoAccountApiResult<AuthResultDto>> LoginAsync(string email, string password, CancellationToken cancellationToken = default)
        => SendAuthRequestAsync("api/v1/auth/login", new LoginRequest(email, password), WinoAccountApiJsonContext.Default.LoginRequest, cancellationToken);

    public Task<WinoAccountApiResult<AuthResultDto>> SignInWithAppleNativeAsync(string identityToken, string authorizationCode, string? givenName, string? familyName, CancellationToken cancellationToken = default)
        => SendAuthRequestAsync("api/v1/auth/apple/native", new NativeAppleAuthRequest(identityToken, authorizationCode, givenName, familyName), WinoAccountApiJsonContext.Default.NativeAppleAuthRequest, cancellationToken);

    public Task<WinoAccountApiResult<AuthResultDto>> SignInWithGoogleNativeAsync(string idToken, CancellationToken cancellationToken = default)
        => SendAuthRequestAsync("api/v1/auth/google/native", new NativeGoogleAuthRequest(idToken), WinoAccountApiJsonContext.Default.NativeGoogleAuthRequest, cancellationToken);

    public Task<WinoAccountApiResult<AuthResultDto>> CompleteExternalSignInAsync(string code, CancellationToken cancellationToken = default)
        => SendAuthRequestAsync("api/v1/auth/external/complete", new CompleteExternalAuthRequest(code), WinoAccountApiJsonContext.Default.CompleteExternalAuthRequest, cancellationToken);

    /// <summary>
    /// The API this app talks to: production, except in a Debug build started with <c>WINO_API_URL</c> naming an API on
    /// this machine (the local lab). Only a loopback address is accepted, and Release builds never read the variable.
    /// </summary>
    private static string ResolveApiUrl()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("WINO_API_URL") is { Length: > 0 } local
            && Uri.TryCreate(local, UriKind.Absolute, out var uri) && uri.IsLoopback)
            return uri.GetLeftPart(UriPartial.Authority) + "/";
#endif
        return ApiUrl;
    }

    /// <summary>The production API starts on winomail.app (see <see cref="WinoAccountExternalAuth.StartUri"/>); a local API directly.</summary>
    public Uri GetExternalSignInAuthorizationUri(string provider)
    {
        var baseAddress = _httpClient.BaseAddress ?? new Uri(ResolveApiUrl());
        return baseAddress.Host == "api.winomail.app"
            ? WinoAccountExternalAuth.StartUri(provider)
            : new Uri(baseAddress, $"api/v1/auth/{provider}/authorize");
    }

    public Task<WinoAccountApiResult<AuthResultDto>> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default)
        => SendAuthRequestAsync("api/v1/auth/refresh", new RefreshRequest(refreshToken), WinoAccountApiJsonContext.Default.RefreshRequest, cancellationToken);

    public Task<ApiEnvelope<EmailConfirmationResendResultDto>> ResendEmailConfirmationAsync(string endpoint, string ticket, CancellationToken cancellationToken = default)
        => SendAnonymousRequestAsync(
            HttpMethod.Post,
            endpoint,
            new ResendEmailConfirmationRequest(ticket),
            WinoAccountApiJsonContext.Default.ResendEmailConfirmationRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeEmailConfirmationResendResultDto,
            cancellationToken);

    public Task<ApiEnvelope<JsonElement>> ForgotPasswordAsync(string email, CancellationToken cancellationToken = default)
        => SendAnonymousRequestAsync(
            HttpMethod.Post,
            "api/v1/auth/forgot-password",
            new ForgotPasswordRequest(email),
            WinoAccountApiJsonContext.Default.ForgotPasswordRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeJsonElement,
            cancellationToken);

    public Task<ApiEnvelope<JsonElement>> LogoutAsync(string refreshToken, CancellationToken cancellationToken = default)
        => SendAnonymousRequestAsync(
            HttpMethod.Post,
            "api/v1/auth/logout",
            new LogoutRequest(refreshToken),
            WinoAccountApiJsonContext.Default.LogoutRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeJsonElement,
            cancellationToken);

    public Task<ApiEnvelope<AuthUserDto>> GetCurrentUserAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync("api/v1/auth/me", WinoAccountApiJsonContext.Default.ApiEnvelopeAuthUserDto, cancellationToken);

    public Task<ApiEnvelope<AuthUserDto>> UpdateProfileAsync(string? displayName, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(HttpMethod.Put, "api/v1/users/me/profile", new UpdateUserProfileRequest(displayName),
            WinoAccountApiJsonContext.Default.UpdateUserProfileRequest, WinoAccountApiJsonContext.Default.ApiEnvelopeAuthUserDto, cancellationToken);

    public Task<ApiEnvelope<AuthUserDto>> UploadAvatarAsync(byte[] payload, CancellationToken cancellationToken = default)
        => SendAuthorizedEnvelopeAsync(() => CreateAuthorizedRequestAsync(HttpMethod.Put, "api/v1/users/me/avatar", () =>
        {
            var multipart = new MultipartFormDataContent();
            var image = new ByteArrayContent(payload);
            image.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            multipart.Add(image, "file", "avatar");
            return multipart;
        }), "api/v1/users/me/avatar", WinoAccountApiJsonContext.Default.ApiEnvelopeAuthUserDto, cancellationToken);

    public Task<ApiEnvelope<AuthUserDto>> DeleteAvatarAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(HttpMethod.Delete, "api/v1/users/me/avatar", WinoAccountApiJsonContext.Default.ApiEnvelopeAuthUserDto, cancellationToken);

    public async Task<(byte[] Payload, Guid Revision)?> GetAvatarAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(() => CreateAuthorizedRequestAsync(HttpMethod.Get, "api/v1/users/me/avatar"), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);
        if (response.Content.Headers.ContentType?.MediaType != "image/png" ||
            !Guid.TryParse(response.Headers.ETag?.Tag.Trim('"'), out var revision))
            throw NonApiResponse(response.StatusCode, null);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (bytes.Length > 1024 * 1024) throw NonApiResponse(response.StatusCode, null);
        return (bytes, revision);
    }

    public async Task<IntelligenceConsentDto> GetIntelligenceConsentAsync(CancellationToken cancellationToken = default)
    {
        var envelope = await SendAuthorizedRequestAsync("api/v1/ai/consent", WinoAccountApiJsonContext.Default.ApiEnvelopeIntelligenceConsentDto, cancellationToken).ConfigureAwait(false);
        return RequireResult(envelope, "Intelligence consent could not be loaded.");
    }

    public async Task<IntelligenceConsentDto> AcceptIntelligenceConsentAsync(string policyVersion, string source, CancellationToken cancellationToken = default)
    {
        var request = new UpdateIntelligenceConsentRequest(policyVersion, source);
        var envelope = await SendAuthorizedRequestAsync(HttpMethod.Put, "api/v1/ai/consent", request, WinoAccountApiJsonContext.Default.UpdateIntelligenceConsentRequest, WinoAccountApiJsonContext.Default.ApiEnvelopeIntelligenceConsentDto, cancellationToken).ConfigureAwait(false);
        return RequireResult(envelope, "Intelligence consent could not be saved.");
    }

    public async Task<IntelligenceConsentDto> RevokeIntelligenceConsentAsync(string source, CancellationToken cancellationToken = default)
    {
        var request = new RevokeIntelligenceConsentRequest(source);
        var envelope = await SendAuthorizedRequestAsync(HttpMethod.Delete, "api/v1/ai/consent", request, WinoAccountApiJsonContext.Default.RevokeIntelligenceConsentRequest, WinoAccountApiJsonContext.Default.ApiEnvelopeIntelligenceConsentDto, cancellationToken).ConfigureAwait(false);
        return RequireResult(envelope, "Intelligence consent could not be revoked.");
    }

    public Task<ApiEnvelope<AppPolicyAcceptanceDto>> AcceptAppPolicyAsync(int version, string source, string platform, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v1/users/me/app-policy/accept",
            new AcceptAppPolicyRequest(version, source, platform),
            WinoAccountApiJsonContext.Default.AcceptAppPolicyRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeAppPolicyAcceptanceDto,
            cancellationToken);

    public Task<ApiEnvelope<AiSummaryResultDto>> SummarizeAsync(IReadOnlyList<MailContentSegment> segments, string targetLanguage, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v2/ai/summarize",
            new SummarizeRequest(segments, targetLanguage),
            WinoAccountApiJsonContext.Default.SummarizeRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeAiSummaryResultDto,
            cancellationToken);

    public Task<ApiEnvelope<AiTranslationResultDto>> TranslateAsync(IReadOnlyList<MailContentSegment> segments, string? sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v3/ai/translate",
            new TranslateRequest(segments, sourceLanguage, targetLanguage),
            WinoAccountApiJsonContext.Default.TranslateRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeAiTranslationResultDto,
            cancellationToken);

    public Task<ApiEnvelope<AiTextResultDto>> RewriteAsync(string html, string mode, string language, string context, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v1/ai/rewrite",
            new LocalizedRewriteRequest(html, mode, language, context),
            WinoAccountApiJsonContext.Default.LocalizedRewriteRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeAiTextResultDto,
            cancellationToken);

    public Task<ApiEnvelope<CheckoutSessionResultDto>> CreateCheckoutSessionAsync(string productCode, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v1/billing/checkout-session",
            new CreateCheckoutSessionRequest(productCode),
            WinoAccountApiJsonContext.Default.CreateCheckoutSessionRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeCheckoutSessionResultDto,
            cancellationToken);

    public Task<ApiEnvelope<CustomerPortalResultDto>> CreateCustomerPortalSessionAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v1/billing/customer-portal-session",
            WinoAccountApiJsonContext.Default.ApiEnvelopeCustomerPortalResultDto,
            cancellationToken);

    public Task<ApiEnvelope<BillingStatusResultDto>> GetBillingStatusAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            "api/v1/billing/status",
            WinoAccountApiJsonContext.Default.ApiEnvelopeBillingStatusResultDto,
            cancellationToken);

    public Task<ApiEnvelope<StoreCollectionsIdTicketResultDto>> CreateStoreCollectionsIdTicketAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v1/store/collections-id-ticket",
            WinoAccountApiJsonContext.Default.ApiEnvelopeStoreCollectionsIdTicketResultDto,
            cancellationToken);

    public Task<ApiEnvelope<StorePurchaseRedeemResultDto>> RedeemStorePurchasesAsync(string storeIdKey, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v1/store/purchases/redeem",
            new RedeemStorePurchaseRequest(storeIdKey),
            WinoAccountApiJsonContext.Default.RedeemStorePurchaseRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeStorePurchaseRedeemResultDto,
            cancellationToken);

    public Task<ApiEnvelope<AppStoreRedeemResultDto>> RedeemAppStoreTransactionsAsync(IReadOnlyList<string> signedTransactions, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v1/store/apple/transactions",
            new RedeemAppStoreTransactionsRequest(signedTransactions),
            WinoAccountApiJsonContext.Default.RedeemAppStoreTransactionsRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeAppStoreRedeemResultDto,
            cancellationToken);

    public Task<ApiEnvelope<AiUsageStatusDto>> GetAiUsageAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            "api/v1/ai/usage",
            WinoAccountApiJsonContext.Default.ApiEnvelopeAiUsageStatusDto,
            cancellationToken);

    public Task<ApiEnvelope<RelayTokenDto>> CreateRelayTokenAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(
            HttpMethod.Post,
            "api/v1/relay/token",
            WinoAccountApiJsonContext.Default.ApiEnvelopeRelayTokenDto,
            cancellationToken);

    public Task<ApiEnvelope<RelayDeviceChallengeDto>> CreateRelayDeviceChallengeAsync(string platform, CancellationToken cancellationToken = default)
        => SendAnonymousRequestAsync(
            HttpMethod.Post,
            "api/v1/relay/devices/challenge",
            new RelayDeviceChallengeRequest(platform),
            WinoAccountApiJsonContext.Default.RelayDeviceChallengeRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeRelayDeviceChallengeDto,
            cancellationToken);

    public Task<ApiEnvelope<RelayDeviceDto>> RegisterRelayDeviceAsync(RegisterRelayDeviceRequest request, CancellationToken cancellationToken = default)
        => SendAnonymousRequestAsync(
            HttpMethod.Post,
            "api/v1/relay/devices",
            request,
            WinoAccountApiJsonContext.Default.RegisterRelayDeviceRequest,
            WinoAccountApiJsonContext.Default.ApiEnvelopeRelayDeviceDto,
            cancellationToken);

    public Task<ApiEnvelope<RelayTokenDto>> CreateRelayTokenForDeviceAsync(Guid deviceId, string credential, RelayDeviceAssertion? assertion, CancellationToken cancellationToken = default)
        => SendDeviceRequestAsync(HttpMethod.Post, "api/v1/relay/token", deviceId, credential, assertion,
            WinoAccountApiJsonContext.Default.ApiEnvelopeRelayTokenDto, cancellationToken);

    public Task<ApiEnvelope<RelayDeviceDto>> LinkRelayDeviceAsync(Guid deviceId, string credential, RelayDeviceAssertion? assertion, CancellationToken cancellationToken = default)
    {
        var endpoint = $"api/v1/relay/devices/{deviceId:D}/link";
        return SendAuthorizedEnvelopeAsync(async () =>
        {
            var request = await CreateAuthorizedRequestAsync(HttpMethod.Post, endpoint).ConfigureAwait(false);
            if (request is not null) AddDeviceHeaders(request, deviceId, credential, assertion);
            return request;
        }, endpoint, WinoAccountApiJsonContext.Default.ApiEnvelopeRelayDeviceDto, cancellationToken);
    }

    public Task<ApiEnvelope<RelayDeviceDto>> UnlinkRelayDeviceAsync(Guid deviceId, string credential, RelayDeviceAssertion? assertion, CancellationToken cancellationToken = default)
        => SendDeviceRequestAsync(HttpMethod.Post, $"api/v1/relay/devices/{deviceId:D}/unlink", deviceId, credential, assertion,
            WinoAccountApiJsonContext.Default.ApiEnvelopeRelayDeviceDto, cancellationToken);

    public Task<ApiEnvelope<JsonElement>> RevokeRelayDeviceAsync(Guid deviceId, string credential, RelayDeviceAssertion? assertion, CancellationToken cancellationToken = default)
        => SendDeviceRequestAsync(HttpMethod.Delete, $"api/v1/relay/devices/{deviceId:D}", deviceId, credential, assertion,
            WinoAccountApiJsonContext.Default.ApiEnvelopeJsonElement, cancellationToken);

    public Task<ApiEnvelope<RelayDeviceListDto>> GetRelayDevicesAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync("api/v1/relay/devices", WinoAccountApiJsonContext.Default.ApiEnvelopeRelayDeviceListDto, cancellationToken);

    public Task<ApiEnvelope<OrganizationStateDto>> GetOrganizationStateAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync("api/v1/users/me/organization", WinoAccountApiJsonContext.Default.ApiEnvelopeOrganizationStateDto, cancellationToken);

    public Task<ApiEnvelope<OrganizationStateDto>> GetOrganizationStateAsync(string clientDescriptor, CancellationToken cancellationToken = default)
        => SendAuthorizedEnvelopeAsync(
            async () =>
            {
                var request = await CreateAuthorizedRequestAsync(HttpMethod.Get, "api/v1/users/me/organization").ConfigureAwait(false);
                if (request != null && !string.IsNullOrWhiteSpace(clientDescriptor))
                    request.Headers.TryAddWithoutValidation("X-Wino-Client", clientDescriptor);

                return request;
            },
            "api/v1/users/me/organization",
            WinoAccountApiJsonContext.Default.ApiEnvelopeOrganizationStateDto,
            cancellationToken);

    public Task<ApiEnvelope<OrganizationTemplateListDto>> GetOrganizationTemplatesAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync("api/v1/users/me/organization/templates", WinoAccountApiJsonContext.Default.ApiEnvelopeOrganizationTemplateListDto, cancellationToken);

    public Task<ApiEnvelope<OrganizationDirectoryDto>> GetOrganizationDirectoryAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync("api/v1/users/me/organization/directory", WinoAccountApiJsonContext.Default.ApiEnvelopeOrganizationDirectoryDto, cancellationToken);

    public Task<ApiEnvelope<OrganizationReportResultDto>> PostOrganizationReportAsync(OrganizationReportRequest request, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(HttpMethod.Post, "api/v1/users/me/organization/reports", request,
            WinoAccountApiJsonContext.Default.OrganizationReportRequest, WinoAccountApiJsonContext.Default.ApiEnvelopeOrganizationReportResultDto, cancellationToken);

    public Task<ApiEnvelope<List<OrganizationMemberReportDto>>> GetOrganizationReportsAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync("api/v1/users/me/organization/reports", WinoAccountApiJsonContext.Default.ApiEnvelopeListOrganizationMemberReportDto, cancellationToken);

    public Uri? ApiBaseUri => _httpClient.BaseAddress;

    public async Task<BusinessSignInCodeResult> RequestBusinessSignInCodeAsync(string email, CancellationToken cancellationToken = default)
    {
        const string endpoint = "api/v1/auth/business/code";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(new BusinessSignInCodeRequest(email), WinoAccountApiJsonContext.Default.BusinessSignInCodeRequest)
            };
            using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            var payload = await ReadPayloadAsync(response, cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                var envelope = ParseEnvelope(response, payload, WinoAccountApiJsonContext.Default.ApiEnvelopeBusinessSignInCodeDto);
                return envelope.Result is { } sent
                    ? BusinessSignInCodeResult.Success(sent.ExpiresInSeconds, sent.ResendAfterSeconds)
                    : BusinessSignInCodeResult.Success(0, 0);
            }

            if (IsHtmlResponse(response) || (string.IsNullOrWhiteSpace(payload) && IsServiceFailureStatus(response.StatusCode)))
                throw NonApiResponse(response.StatusCode, null);

            var retryAfter = response.Headers.RetryAfter is { } header
                ? header.Delta ?? (header.Date is { } date ? date - DateTimeOffset.UtcNow : null)
                : null;

            return BusinessSignInCodeResult.Failure(
                ExtractErrorCode(payload) ?? FormatHttpStatus(response),
                ExtractErrorMessage(payload),
                retryAfter,
                ReadDateDetail(ExtractDetails(payload), "blockedUntilUtc"));
        }
        catch (WinoAccountApiException ex)
        {
            return BusinessSignInCodeResult.Failure(ex.ErrorCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.Error(ex, "Wino account request {Endpoint} failed unexpectedly.", endpoint);
            return BusinessSignInCodeResult.Failure(ex.GetType().Name, ex.Message);
        }
    }

    public Task<WinoAccountApiResult<AuthResultDto>> VerifyBusinessSignInCodeAsync(string email, string code, CancellationToken cancellationToken = default)
        => SendAuthRequestAsync("api/v1/auth/business/verify", new BusinessSignInVerifyRequest(email, code), WinoAccountApiJsonContext.Default.BusinessSignInVerifyRequest, cancellationToken);

    public Task<ApiEnvelope<JoinOrganizationResultDto>> JoinOrganizationAsync(CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(HttpMethod.Post, "api/v1/organizations/join", WinoAccountApiJsonContext.Default.ApiEnvelopeJoinOrganizationResultDto, cancellationToken);

    /// <summary>The API answers 204 without a body, which <see cref="ParseEnvelope{T}"/> would read as a failure.</summary>
    public async Task<ApiEnvelope<JsonElement>> CancelOrganizationJoinRequestAsync(CancellationToken cancellationToken = default)
    {
        const string endpoint = "api/v1/organizations/join";
        try
        {
            using var response = await SendAuthorizedAsync(() => CreateAuthorizedRequestAsync(HttpMethod.Delete, endpoint), cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return ApiEnvelope<JsonElement>.Success(default);

            return await ReadEnvelopeAsync(response, WinoAccountApiJsonContext.Default.ApiEnvelopeJsonElement, cancellationToken).ConfigureAwait(false);
        }
        catch (WinoAccountApiException ex)
        {
            return ApiEnvelope<JsonElement>.Failure(ex.ErrorCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.Error(ex, "Wino account request {Endpoint} failed unexpectedly.", endpoint);
            return ApiEnvelope<JsonElement>.Failure(ex.Message);
        }
    }

    public Task<ApiEnvelope<OrganizationStateDto>> AcceptOrganizationInviteAsync(Guid inviteId, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(HttpMethod.Post, $"api/v1/organizations/invites/{inviteId:D}/accept", WinoAccountApiJsonContext.Default.ApiEnvelopeOrganizationStateDto, cancellationToken);

    private static DateTimeOffset? ReadDateDetail(JsonElement? details, string name)
        => details is { ValueKind: JsonValueKind.Object } element
           && element.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.String
           && value.TryGetDateTimeOffset(out var date)
            ? date
            : null;

    public async Task<OrganizationDeviceReportResult> PostOrganizationDeviceReportAsync(OrganizationDeviceReportRequest request, CancellationToken cancellationToken = default)
    {
        const string endpoint = "api/v1/users/me/organization/device-report";
        try
        {
            using var response = await SendAuthorizedAsync(
                () => CreateAuthorizedRequestAsync(HttpMethod.Post, endpoint,
                    () => JsonContent.Create(request, WinoAccountApiJsonContext.Default.OrganizationDeviceReportRequest)),
                cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
                return OrganizationDeviceReportResult.Accepted;

            if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                return OrganizationDeviceReportResult.RateLimited;

            _logger.Warning("Wino account request {Endpoint} answered {Status}.", endpoint, (int)response.StatusCode);
            return OrganizationDeviceReportResult.Failed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.Warning(ex, "Wino account request {Endpoint} failed.", endpoint);
            return OrganizationDeviceReportResult.Failed;
        }
    }

    private static void AddDeviceHeaders(HttpRequestMessage request, Guid deviceId, string credential, RelayDeviceAssertion? assertion)
    {
        request.Headers.TryAddWithoutValidation(RelayDeviceHeaders.Device, deviceId.ToString("D"));
        request.Headers.TryAddWithoutValidation(RelayDeviceHeaders.Credential, credential);
        if (assertion is not null)
        {
            request.Headers.TryAddWithoutValidation(RelayDeviceHeaders.Nonce, assertion.Nonce);
            request.Headers.TryAddWithoutValidation(RelayDeviceHeaders.Assertion, assertion.Assertion);
        }
    }

    /// <summary>An API call authenticated by the relay device credential headers instead of a Wino Account. Never logs them.</summary>
    private async Task<ApiEnvelope<TResponse>> SendDeviceRequestAsync<TResponse>(HttpMethod method, string endpoint, Guid deviceId, string credential,
        RelayDeviceAssertion? assertion, JsonTypeInfo<ApiEnvelope<TResponse>> responseTypeInfo, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(method, endpoint);
            AddDeviceHeaders(request, deviceId, credential, assertion);
            using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            return await ReadEnvelopeAsync(response, responseTypeInfo, cancellationToken).ConfigureAwait(false);
        }
        catch (WinoAccountApiException ex)
        {
            return ApiEnvelope<TResponse>.Failure(ex.ErrorCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.Error(ex, "Wino account device request {Endpoint} failed unexpectedly.", endpoint);
            return ApiEnvelope<TResponse>.Failure(ex.Message);
        }
    }

    public async Task<WinoSyncSnapshotDownload?> GetSyncSnapshotAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(HttpMethod.Get, "api/v1/users/me/snapshot"),
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return null;
        }

        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);

        if (IsHtmlResponse(response))
        {
            throw NonApiResponse(response.StatusCode, null);
        }

        byte[] payload;
        try
        {
            payload = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw ServiceUnavailable(ex, response.StatusCode);
        }

        if (payload.Length == 0)
        {
            return null;
        }

        return new WinoSyncSnapshotDownload(payload, ReadRevision(response, SyncSnapshotFormat.RevisionHeaderName));
    }

    public async Task<UserSyncSnapshotStatusDto?> GetSyncSnapshotStatusAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(HttpMethod.Get, "api/v1/users/me/snapshot/status"),
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return null;
        }

        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);
        var envelope = await ReadEnvelopeAsync(
            response,
            WinoAccountApiJsonContext.Default.ApiEnvelopeUserSyncSnapshotStatusDto,
            cancellationToken).ConfigureAwait(false);

        return envelope.IsSuccess ? envelope.Result : null;
    }

    public async Task<UserSyncSnapshotStatusDto> PutSyncSnapshotAsync(byte[] payload, long? expectedRevision = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);

        using var response = await SendAuthorizedAsync(
            async () =>
            {
                var request = await CreateAuthorizedRequestAsync(
                    HttpMethod.Put,
                    "api/v1/users/me/snapshot",
                    () =>
                    {
                        var content = new ByteArrayContent(payload);
                        content.Headers.ContentType = new MediaTypeHeaderValue(SyncSnapshotFormat.ContentType);
                        return content;
                    }).ConfigureAwait(false);

                if (request != null && expectedRevision is { } revision)
                {
                    request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{revision}\""));
                }

                return request;
            },
            cancellationToken).ConfigureAwait(false);

        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);

        var envelope = await ReadEnvelopeAsync(response, WinoAccountApiJsonContext.Default.ApiEnvelopeUserSyncSnapshotStatusDto, cancellationToken).ConfigureAwait(false);
        if (envelope.IsSuccess && envelope.Result != null)
        {
            return envelope.Result;
        }

        throw new WinoAccountApiException(envelope.ErrorCode ?? "Snapshot upload failed.", response.StatusCode);
    }

    public async Task<UserMailboxSyncListDto> GetMailboxesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(HttpMethod.Get, "api/v1/users/me/mailboxes"),
            cancellationToken).ConfigureAwait(false);

        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);

        var envelope = await ReadEnvelopeAsync(response, WinoAccountApiJsonContext.Default.ApiEnvelopeUserMailboxSyncListDto, cancellationToken).ConfigureAwait(false);
        if (envelope.IsSuccess && envelope.Result != null)
        {
            return envelope.Result;
        }

        throw new WinoAccountApiException(envelope.ErrorCode ?? "Mailbox synchronization request failed.", response.StatusCode);
    }

    public async Task ReplaceMailboxesAsync(ReplaceUserMailboxesRequestDto request, CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(
                HttpMethod.Put,
                "api/v1/users/me/mailboxes",
                () => JsonContent.Create(request, WinoAccountApiJsonContext.Default.ReplaceUserMailboxesRequestDto)),
            cancellationToken).ConfigureAwait(false);

        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private const string MailIntelligenceRoot = "api/v2/ai/intelligence";

    /// <summary>The server transport key uploads are encrypted to. Public material; bearer only.</summary>
    public async Task<IntelligenceTransportKeyDto> GetIntelligenceTransportKeyAsync(CancellationToken cancellationToken = default)
        => RequireResult(await SendAuthorizedRequestAsync(
            HttpMethod.Get,
            $"{MailIntelligenceRoot}/transport-key",
            WinoAccountApiJsonContext.Default.ApiEnvelopeIntelligenceTransportKeyDto,
            cancellationToken).ConfigureAwait(false), "Loading the intelligence transport key failed.");

    public async IAsyncEnumerable<MailIntelligenceStreamFrame> StreamMailIntelligenceAsync(
        Guid mailboxId,
        MailIntelligenceStreamRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var body = JsonSerializer.SerializeToUtf8Bytes(request, MailIntelligenceStreamJsonContext.Default.MailIntelligenceStreamRequest);
        HttpResponseMessage response;
        try
        {
            if (body.Length > MailIntelligenceStreamLimits.MaxRequestBytes)
            {
                throw new WinoAccountApiException(ApiErrorCodes.IntelligenceUploadTooLarge, HttpStatusCode.RequestEntityTooLarge);
            }

            response = await SendAuthorizedAsync(
                () => CreateAuthorizedRequestAsync(
                    HttpMethod.Post,
                    $"api/v3/ai/intelligence/mailboxes/{mailboxId:D}/messages:stream",
                    () =>
                    {
                        var content = new ByteArrayContent(body);
                        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                        return content;
                    }),
                cancellationToken,
                HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(body);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw await ReadStreamRefusalAsync(response, cancellationToken).ConfigureAwait(false);
            }

            if (IsHtmlResponse(response))
            {
                throw NonApiResponse(response.StatusCode, null);
            }

            Stream stream;
            try
            {
                stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                throw ServiceUnavailable(ex, response.StatusCode);
            }

            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            await foreach (var frame in MailIntelligenceStreamReader.ReadFramesAsync(reader, cancellationToken).ConfigureAwait(false))
            {
                yield return frame;
            }
        }
    }

    /// <summary>
    /// The refusal of a stream request, before any frame. Unlike other intelligence calls the
    /// error code is kept as is (quota included) and a 429 carries its Retry-After.
    /// </summary>
    private async Task<WinoAccountApiException> ReadStreamRefusalAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var payload = await ReadPayloadAsync(response, cancellationToken).ConfigureAwait(false);
        var retryAfter = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - DateTimeOffset.UtcNow,
            _ => (TimeSpan?)null,
        };

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return new WinoAccountApiException(ExtractErrorCode(payload) ?? ApiErrorCodes.RateLimited, response.StatusCode)
            {
                RetryAfter = retryAfter,
                ErrorReason = ReadErrorReason(response, payload),
            };
        }

        if (IsHtmlResponse(response) || (string.IsNullOrWhiteSpace(payload) && IsServiceFailureStatus(response.StatusCode)))
        {
            return NonApiResponse(response.StatusCode, null);
        }

        return new WinoAccountApiException(
            ExtractErrorCode(payload) ?? FormatHttpStatus(response),
            response.StatusCode)
        {
            RetryAfter = retryAfter,
            ErrorReason = ReadErrorReason(response, payload),
        };
    }

    public async Task DeleteLegacyMailIntelligenceJobAsync(Guid mailboxId, Guid jobId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(HttpMethod.Delete, $"{MailIntelligenceRoot}/mailboxes/{mailboxId:D}/jobs/{jobId:D}"),
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Processes one mail synchronously. The response carries the Classification artifact always and
    /// the Enrichment artifact whenever Classification selected the message for the briefing.
    /// </summary>
    public async Task<AnalyzeMailResponseDto> AnalyzeMailAsync(
        Guid mailboxId,
        byte[] encryptedEnvelope,
        string language,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(encryptedEnvelope);
        var endpoint = $"{MailIntelligenceRoot}/mailboxes/{mailboxId:D}/messages:analyze?language={Uri.EscapeDataString(language)}";
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(
                HttpMethod.Post,
                endpoint,
                () =>
                {
                    var content = new ByteArrayContent(encryptedEnvelope);
                    content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    return content;
                }),
            cancellationToken).ConfigureAwait(false);

        var envelope = await ReadEnvelopeAsync(
            response,
            WinoAccountApiJsonContext.Default.ApiEnvelopeAnalyzeMailResponseDto,
            cancellationToken).ConfigureAwait(false);
        return RequireResult(envelope, "Analyzing the message failed.");
    }

    private static T RequireResult<T>(ApiEnvelope<T> envelope, string fallback) where T : class
        => envelope.IsSuccess && envelope.Result is not null
            ? envelope.Result
            : throw IntelligenceApiFailure(envelope.ErrorCode, fallback, envelope.Message);

    private async Task<WinoAccountApiResult<AuthResultDto>> SendAuthRequestAsync<TRequest>(string endpoint, TRequest request, JsonTypeInfo<TRequest> typeInfo, CancellationToken cancellationToken)
    {
        try
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(request, typeInfo)
            };
            using var response = await SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);

            var payload = await ReadPayloadAsync(response, cancellationToken).ConfigureAwait(false);
            var envelope = ParseEnvelope(response, payload, WinoAccountApiJsonContext.Default.ApiEnvelopeAuthResultDto);

            if (envelope.IsSuccess && envelope.Result != null)
            {
                return WinoAccountApiResult<AuthResultDto>.Success(envelope.Result);
            }

            var errorMessage = ExtractErrorMessage(payload) ?? response.ReasonPhrase;
            var errorDetails = ExtractDetails(payload);

            return WinoAccountApiResult<AuthResultDto>.Failure(envelope.ErrorCode ?? FormatHttpStatus(response), errorMessage, errorDetails);
        }
        catch (WinoAccountApiException ex)
        {
            return WinoAccountApiResult<AuthResultDto>.Failure(ex.ErrorCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.Error(ex, "Wino account request {Endpoint} failed unexpectedly.", endpoint);
            return WinoAccountApiResult<AuthResultDto>.Failure(ex.GetType().Name, ex.Message);
        }
    }

    private static InvalidOperationException IntelligenceApiFailure(string? errorCode, string fallbackMessage, string? message)
        => errorCode switch
        {
            ApiErrorCodes.AiQuotaExceeded => new InvalidOperationException(Translator.Intelligence_QuotaExceeded),
            OrganizationApiErrorCodes.AiOrganizationLimitReached => new WinoAccountApiException(errorCode)
            {
                ErrorReason = OrganizationIntelligenceTexts.ParseReason(message),
            },
            _ => new WinoAccountApiException(errorCode ?? fallbackMessage),
        };

    /// <summary>The reason header of an organization seat's refusal, else the reason its message names.</summary>
    private static string? ReadErrorReason(HttpResponseMessage response, string? payload)
    {
        var header = response.Headers.TryGetValues(OrganizationApiErrorCodes.ErrorReasonHeader, out var values)
            ? values.FirstOrDefault()
            : null;
        return OrganizationIntelligenceTexts.ParseReason(header) ?? OrganizationIntelligenceTexts.ParseReason(ExtractErrorMessage(payload));
    }

    private static string? ExtractErrorMessage(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            return TryGetErrorMessage(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ExtractErrorCode(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            return TryGetStringProperty(document.RootElement, "errorCode", out var errorCode)
                ? errorCode
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? ExtractDetails(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("details", out var details))
            {
                return null;
            }

            return details.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TryGetErrorMessage(JsonElement element)
    {
        if (TryGetStringProperty(element, "errorMessage", out var errorMessage))
        {
            return errorMessage;
        }

        if (TryGetStringProperty(element, "message", out var message))
        {
            return message;
        }

        if (TryGetStringProperty(element, "detail", out var detail))
        {
            return detail;
        }

        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("error", out var errorElement))
        {
            return TryGetErrorMessage(errorElement);
        }

        return null;
    }

    private static bool TryGetStringProperty(JsonElement element, string propertyName, out string? value)
    {
        value = null;

        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var property))
        {
            return false;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString();
        return !string.IsNullOrWhiteSpace(value);
    }

    private async Task EnsureSuccessResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var payload = await ReadPayloadAsync(response, cancellationToken).ConfigureAwait(false);
        if (IsHtmlResponse(response) || (string.IsNullOrWhiteSpace(payload) && IsServiceFailureStatus(response.StatusCode)))
        {
            throw NonApiResponse(response.StatusCode, null);
        }

        throw new WinoAccountApiException(
            ExtractErrorCode(payload)
            ?? ExtractErrorMessage(payload)
            ?? FormatHttpStatus(response),
            response.StatusCode)
        {
            ErrorReason = ReadErrorReason(response, payload),
        };
    }

    private Task<ApiEnvelope<TResponse>> SendAuthorizedRequestAsync<TResponse>(string endpoint, JsonTypeInfo<ApiEnvelope<TResponse>> typeInfo, CancellationToken cancellationToken)
        => SendAuthorizedRequestAsync(HttpMethod.Get, endpoint, typeInfo, cancellationToken);

    private async Task<ApiEnvelope<TResponse>> SendAnonymousRequestAsync<TRequest, TResponse>(HttpMethod method,
                                                                                               string endpoint,
                                                                                               TRequest requestBody,
                                                                                               JsonTypeInfo<TRequest> requestTypeInfo,
                                                                                               JsonTypeInfo<ApiEnvelope<TResponse>> responseTypeInfo,
                                                                                               CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(method, endpoint)
            {
                Content = JsonContent.Create(requestBody, requestTypeInfo)
            };

            using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            return await ReadEnvelopeAsync(response, responseTypeInfo, cancellationToken).ConfigureAwait(false);
        }
        catch (WinoAccountApiException ex)
        {
            return ApiEnvelope<TResponse>.Failure(ex.ErrorCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.Error(ex, "Wino account request {Endpoint} failed unexpectedly.", endpoint);
            return ApiEnvelope<TResponse>.Failure(ex.Message);
        }
    }

    private Task<ApiEnvelope<TResponse>> SendAuthorizedRequestAsync<TResponse>(HttpMethod method, string endpoint, JsonTypeInfo<ApiEnvelope<TResponse>> typeInfo, CancellationToken cancellationToken)
        => SendAuthorizedEnvelopeAsync(() => CreateAuthorizedRequestAsync(method, endpoint), endpoint, typeInfo, cancellationToken);

    private Task<ApiEnvelope<TResponse>> SendAuthorizedRequestAsync<TRequest, TResponse>(HttpMethod method,
                                                                                          string endpoint,
                                                                                          TRequest requestBody,
                                                                                          JsonTypeInfo<TRequest> requestTypeInfo,
                                                                                          JsonTypeInfo<ApiEnvelope<TResponse>> responseTypeInfo,
                                                                                          CancellationToken cancellationToken)
        => SendAuthorizedEnvelopeAsync(
            () => CreateAuthorizedRequestAsync(method, endpoint, () => JsonContent.Create(requestBody, requestTypeInfo)),
            endpoint,
            responseTypeInfo,
            cancellationToken);

    private async Task<ApiEnvelope<TResponse>> SendAuthorizedEnvelopeAsync<TResponse>(Func<Task<HttpRequestMessage?>> requestFactory,
                                                                                       string endpoint,
                                                                                       JsonTypeInfo<ApiEnvelope<TResponse>> typeInfo,
                                                                                       CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendAuthorizedAsync(requestFactory, cancellationToken).ConfigureAwait(false);
            return await ReadEnvelopeAsync(response, typeInfo, cancellationToken).ConfigureAwait(false);
        }
        catch (WinoAccountApiException ex)
        {
            return ApiEnvelope<TResponse>.Failure(ex.ErrorCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (ex is not OperationCanceledException)
            {
                _logger.Error(ex, "Wino account request {Endpoint} failed unexpectedly.", endpoint);
            }

            return ApiEnvelope<TResponse>.Failure(ex.Message);
        }
    }

    private const string AssistantInterpretEndpoint = "api/v2/assistant/interpret";
    private const string AssistantComposeEndpoint = "api/v2/assistant/compose";
    private const string AgentBrainEndpoint = "api/v1/users/me/brain";

    public Task<ApiEnvelope<AssistantComposeResult>> ComposeAssistantAsync(AssistantComposeRequest request, CancellationToken cancellationToken = default)
        => SendAuthorizedRequestAsync(HttpMethod.Post, AssistantComposeEndpoint, request,
            WinoAccountApiJsonContext.Default.AssistantComposeRequest, WinoAccountApiJsonContext.Default.ApiEnvelopeAssistantComposeResult, cancellationToken);

    public async Task<UserAgentBrainStatusDto?> GetAgentBrainStatusAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(HttpMethod.Get, AgentBrainEndpoint + "/status"),
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NoContent)
            return null;

        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);
        var envelope = await ReadEnvelopeAsync(response, WinoAccountApiJsonContext.Default.ApiEnvelopeUserAgentBrainStatusDto, cancellationToken).ConfigureAwait(false);
        return envelope.IsSuccess ? envelope.Result : null;
    }

    public async Task<WinoAgentBrainDownload?> GetAgentBrainAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(HttpMethod.Get, AgentBrainEndpoint),
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NoContent)
            return null;

        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);
        if (IsHtmlResponse(response))
            throw NonApiResponse(response.StatusCode, null);

        byte[] payload;
        try
        {
            payload = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw ServiceUnavailable(ex, response.StatusCode);
        }

        return payload.Length == 0 ? null : new WinoAgentBrainDownload(payload, ReadRevision(response, AgentBrainFormat.RevisionHeaderName));
    }

    public async Task<UserAgentBrainStatusDto> PutAgentBrainAsync(byte[] payload, long? expectedRevision = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);

        using var response = await SendAuthorizedAsync(
            async () =>
            {
                var request = await CreateAuthorizedRequestAsync(HttpMethod.Put, AgentBrainEndpoint, () =>
                {
                    var content = new ByteArrayContent(payload);
                    content.Headers.ContentType = new MediaTypeHeaderValue(AgentBrainFormat.ContentType);
                    return content;
                }).ConfigureAwait(false);

                if (request != null && expectedRevision is { } revision)
                    request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{revision}\""));

                return request;
            },
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var conflict = await ReadEnvelopeAsync(response, WinoAccountApiJsonContext.Default.ApiEnvelopeUserAgentBrainStatusDto, cancellationToken).ConfigureAwait(false);
            throw new WinoAgentBrainConflictException(ReadCurrentRevision(conflict.Details));
        }

        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);
        var envelope = await ReadEnvelopeAsync(response, WinoAccountApiJsonContext.Default.ApiEnvelopeUserAgentBrainStatusDto, cancellationToken).ConfigureAwait(false);
        if (envelope.IsSuccess && envelope.Result != null)
            return envelope.Result;

        throw new WinoAccountApiException(envelope.ErrorCode ?? "Brain upload failed.", response.StatusCode);
    }

    public async Task DeleteAgentBrainAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(
            () => CreateAuthorizedRequestAsync(HttpMethod.Delete, AgentBrainEndpoint),
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessResponseAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The <c>currentRevision</c> of a conflict envelope's details (an untyped object in the envelope).</summary>
    private static long ReadCurrentRevision(object? details)
    {
        if (details is JsonElement element && element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals("currentRevision", StringComparison.OrdinalIgnoreCase) && property.Value.TryGetInt64(out var revision))
                    return revision;
            }
        }

        return 0;
    }

    private static long ReadRevision(HttpResponseMessage response, string headerName)
    {
        if (response.Headers.TryGetValues(headerName, out var values) && long.TryParse(values.FirstOrDefault(), out var revision))
            return revision;

        var tag = response.Headers.ETag?.Tag?.Trim('"');
        return long.TryParse(tag, out var etagRevision) ? etagRevision : 0;
    }

    public async Task<VoiceConnectResult> ConnectAssistantAsync(CancellationToken cancellationToken = default)
    {
        var session = await _sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (session is null || session.IsInvalid)
            return VoiceConnectResult.Failed(WinoAccountClientErrorCodes.SignInRequired);

        // Behind the Cloudflare tunnel a refused upgrade arrives as a bare 502 without the error header, so an expired
        // token is never reported as SESSION_INVALID: refresh it before connecting instead of waiting for the 401.
        var account = await _databaseService.Connection.Table<WinoAccount>().FirstOrDefaultAsync().ConfigureAwait(false);
        if (account is not null && account.AccessTokenExpiresAtUtc <= DateTime.UtcNow.AddMinutes(1))
        {
            try
            {
                await TryRefreshAccessTokenAsync(session, null, cancellationToken).ConfigureAwait(false);
            }
            catch (WinoAccountApiException)
            {
            }
        }

        var accessToken = await GetAccessTokenAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken))
            return VoiceConnectResult.Failed(WinoAccountClientErrorCodes.SignInRequired);

        var result = await TryConnectAssistantAsync(accessToken, cancellationToken).ConfigureAwait(false);
        if (result.ErrorCode != ApiErrorCodes.SessionInvalid)
            return result;

        if (!await TryRefreshAccessTokenAsync(session, accessToken, cancellationToken).ConfigureAwait(false))
            return result;

        accessToken = await GetAccessTokenAsync().ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(accessToken)
            ? VoiceConnectResult.Failed(WinoAccountClientErrorCodes.SignInRequired)
            : await TryConnectAssistantAsync(accessToken, cancellationToken).ConfigureAwait(false);
    }

    private async Task<VoiceConnectResult> TryConnectAssistantAsync(string accessToken, CancellationToken cancellationToken)
    {
        var baseAddress = _httpClient.BaseAddress ?? new Uri(ResolveApiUrl());
        var builder = new UriBuilder(new Uri(baseAddress, AssistantInterpretEndpoint))
        {
            Scheme = baseAddress.Scheme == Uri.UriSchemeHttps ? "wss" : "ws"
        };

        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {accessToken}");
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
        if (builder.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            socket.Options.RemoteCertificateValidationCallback = static (_, _, _, _) => true;

        try
        {
            await socket.ConnectAsync(builder.Uri, cancellationToken).ConfigureAwait(false);
            return new VoiceConnectResult(socket, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            socket.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is WebSocketException or HttpRequestException or OperationCanceledException)
        {
            var status = socket.HttpStatusCode;
            var headers = socket.HttpResponseHeaders;
            var headerCode = headers is not null && headers.TryGetValue(ApiErrorHeaders.ErrorCode, out var values)
                ? values.FirstOrDefault()
                : null;
            var headerReason = headers is not null && headers.TryGetValue(OrganizationApiErrorCodes.ErrorReasonHeader, out var reasons)
                ? OrganizationIntelligenceTexts.ParseReason(reasons.FirstOrDefault())
                : null;
            socket.Dispose();

            var code = !string.IsNullOrWhiteSpace(headerCode)
                ? headerCode
                : status switch
                {
                    HttpStatusCode.Unauthorized => ApiErrorCodes.SessionInvalid,
                    HttpStatusCode.Forbidden => VoiceClientErrorCodes.AccessDenied,
                    HttpStatusCode.Conflict => ApiErrorCodes.IntelligenceConsentVersionOutdated,
                    HttpStatusCode.TooManyRequests => ApiErrorCodes.RateLimited,
                    HttpStatusCode.ServiceUnavailable => ApiErrorCodes.AiProviderUnavailable,
                    _ => WinoAccountClientErrorCodes.ServiceUnavailable
                };

            _logger.Warning("The assistant socket could not be opened: HTTP {StatusCode}, {ErrorCode}. {Reason}",
                (int)status, code, ex.GetBaseException().Message);
            return VoiceConnectResult.Failed(code, headerReason);
        }
    }

    private async Task<HttpRequestMessage?> CreateAuthorizedRequestAsync(HttpMethod method, string endpoint, Func<HttpContent>? contentFactory = null)
    {
        var accessToken = await GetAccessTokenAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken))
            return null;

        var request = new HttpRequestMessage(method, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = contentFactory?.Invoke();
        return request;
    }

    /// <summary>
    /// Sends a bearer request, refreshing the access token once on 401.
    /// Throws <see cref="WinoAccountApiException"/> when no account is signed in or the service cannot be reached.
    /// </summary>
    private async Task<HttpResponseMessage> SendAuthorizedAsync(
        Func<Task<HttpRequestMessage?>> requestFactory,
        CancellationToken cancellationToken,
        HttpCompletionOption completionOption = HttpCompletionOption.ResponseContentRead)
    {
        var session = await _sessions.CaptureAsync(cancellationToken).ConfigureAwait(false)
            ?? throw WinoAccountApiException.SignInRequired();
        if (session.IsInvalid)
            throw WinoAccountApiException.SignInRequired();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.CancellationToken);
        cancellationToken = linked.Token;
        using var initialRequest = await requestFactory().ConfigureAwait(false)
            ?? throw WinoAccountApiException.SignInRequired();

        var response = await SendAsync(initialRequest, cancellationToken, completionOption).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            response.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        bool refreshed;
        try
        {
            refreshed = await TryRefreshAccessTokenAsync(session, initialRequest.Headers.Authorization?.Parameter, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            response.Dispose();
            throw;
        }

        if (!refreshed)
        {
            return response;
        }

        response.Dispose();

        using var retryRequest = await requestFactory().ConfigureAwait(false)
            ?? throw WinoAccountApiException.SignInRequired();

        var retryResponse = await SendAsync(retryRequest, cancellationToken, completionOption).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            retryResponse.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }

        return retryResponse;
    }

    /// <summary>
    /// The only place requests leave the client. Connection failures and <see cref="HttpClient.Timeout"/>
    /// become <see cref="WinoAccountClientErrorCodes.ServiceUnavailable"/>; caller cancellation stays an
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        HttpCompletionOption completionOption = HttpCompletionOption.ResponseContentRead)
    {
        try
        {
            return await _httpClient.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw ServiceUnavailable(ex, ex.StatusCode);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw ServiceUnavailable(ex, null);
        }
    }

    private async Task<string> ReadPayloadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw ServiceUnavailable(ex, response.StatusCode);
        }
    }

    private async Task<ApiEnvelope<T>> ReadEnvelopeAsync<T>(HttpResponseMessage response, JsonTypeInfo<ApiEnvelope<T>> typeInfo, CancellationToken cancellationToken)
    {
        var payload = await ReadPayloadAsync(response, cancellationToken).ConfigureAwait(false);
        return ParseEnvelope(response, payload, typeInfo);
    }

    /// <summary>
    /// Parses an API envelope. A body that is not API JSON (a proxy or hosting error page, a captive portal)
    /// never reaches the caller as a JSON parse error; it becomes a service failure.
    /// </summary>
    private ApiEnvelope<T> ParseEnvelope<T>(HttpResponseMessage response, string? payload, JsonTypeInfo<ApiEnvelope<T>> typeInfo)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            if (IsServiceFailureStatus(response.StatusCode))
            {
                throw NonApiResponse(response.StatusCode, null);
            }

            return ApiEnvelope<T>.Failure(FormatHttpStatus(response));
        }

        if (IsHtmlResponse(response))
        {
            throw NonApiResponse(response.StatusCode, null);
        }

        try
        {
            return JsonSerializer.Deserialize(payload, typeInfo) ?? ApiEnvelope<T>.Failure(FormatHttpStatus(response));
        }
        catch (JsonException ex)
        {
            throw NonApiResponse(response.StatusCode, ex);
        }
    }

    private WinoAccountApiException ServiceUnavailable(Exception exception, HttpStatusCode? statusCode)
    {
        _logger.Warning("Wino account service is unreachable ({StatusCode}): {Reason}",
            (int?)statusCode, exception.GetBaseException().Message);
        return WinoAccountApiException.ServiceUnavailable(exception, statusCode);
    }

    private WinoAccountApiException NonApiResponse(HttpStatusCode statusCode, Exception? exception)
    {
        _logger.Warning("Wino account service returned a non-API response with HTTP {StatusCode}.", (int)statusCode);
        return (int)statusCode >= 400
            ? WinoAccountApiException.ServiceUnavailable(exception, statusCode)
            : WinoAccountApiException.InvalidResponse(statusCode, exception);
    }

    private static bool IsServiceFailureStatus(HttpStatusCode statusCode)
        => (int)statusCode >= 500 || statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;

    private static bool IsHtmlResponse(HttpResponseMessage response)
        => response.Content.Headers.ContentType?.MediaType is string mediaType &&
           (mediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) ||
            mediaType.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase));

    private static string FormatHttpStatus(HttpResponseMessage response)
        => $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}".Trim();

    private async Task<string?> GetAccessTokenAsync()
    {
        var account = await _databaseService.Connection.Table<WinoAccount>().FirstOrDefaultAsync().ConfigureAwait(false);
        if (account is not null)
            await _credentialPersistence.RestoreWinoAccountSecretsAsync(account).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(account?.AccessToken) ? null : account.AccessToken;
    }

    private async Task<bool> TryRefreshAccessTokenAsync(WinoAccountSession session, string? rejectedAccessToken, CancellationToken cancellationToken)
    {
        string? refreshError = null;
        var refreshed = await _sessions.RefreshCredentialsAsync(session, rejectedAccessToken, async (account, token) =>
        {
            var result = await RefreshAsync(account.RefreshToken, token).ConfigureAwait(false);
            if (result.IsSuccess && result.Result is not null)
                return MapAccount(result.Result, account.LastAuthenticatedUtc);

            // An unreachable service says nothing about the credentials; do not report it as a 401.
            if (WinoAccountClientErrorCodes.IsServiceFailure(result.ErrorCode))
                throw new WinoAccountApiException(result.ErrorCode!);

            refreshError = result.ErrorCode;
            return null;
        }, cancellationToken).ConfigureAwait(false);

        if (refreshed is null && WinoAccountClientErrorCodes.IsDeadSession(refreshError))
            await _sessions.MarkInvalidAsync(session, refreshError!, CancellationToken.None).ConfigureAwait(false);

        return refreshed is not null;
    }

    private static WinoAccount MapAccount(AuthResultDto result, DateTime lastAuthenticatedUtc)
        => new()
        {
            Id = result.User.UserId,
            Email = result.User.Email,
            DisplayName = result.User.DisplayName ?? result.User.Email,
            AvatarRevision = result.User.AvatarRevision,
            AccountStatus = result.User.AccountStatus,
            HasPassword = result.User.HasPassword,
            HasGoogleLogin = result.User.HasGoogleLogin,
            HasFacebookLogin = result.User.HasFacebookLogin,
            HasAppleLogin = result.User.HasAppleLogin,
            HasMicrosoftLogin = result.User.HasMicrosoftLogin,
            IsUnlimitedAccountsEnabled = result.User.IsUnlimitedAccountsEnabled,
            IsProEnabled = result.User.IsProEnabled,
            AccessToken = result.AccessToken,
            AccessTokenExpiresAtUtc = result.AccessTokenExpiresAtUtc.UtcDateTime,
            RefreshToken = result.RefreshToken,
            RefreshTokenExpiresAtUtc = result.RefreshTokenExpiresAtUtc.UtcDateTime,
            LastAuthenticatedUtc = lastAuthenticatedUtc == default ? DateTime.UtcNow : lastAuthenticatedUtc
        };

    private static bool ValidateCertificate(HttpRequestMessage requestMessage, X509Certificate2? certificate, X509Chain? chain, System.Net.Security.SslPolicyErrors sslPolicyErrors)
    {
        if (requestMessage.RequestUri?.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        return sslPolicyErrors == System.Net.Security.SslPolicyErrors.None;
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(UpdateUserProfileRequest))]
[JsonSerializable(typeof(RegisterRequest))]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(NativeAppleAuthRequest))]
[JsonSerializable(typeof(NativeGoogleAuthRequest))]
[JsonSerializable(typeof(CompleteExternalAuthRequest))]
[JsonSerializable(typeof(RefreshRequest))]
[JsonSerializable(typeof(LogoutRequest))]
[JsonSerializable(typeof(ResendEmailConfirmationRequest))]
[JsonSerializable(typeof(ForgotPasswordRequest))]
[JsonSerializable(typeof(SummarizeRequest))]
[JsonSerializable(typeof(TranslateRequest))]
[JsonSerializable(typeof(RewriteRequest))]
[JsonSerializable(typeof(LocalizedRewriteRequest))]
[JsonSerializable(typeof(CreateCheckoutSessionRequest))]
[JsonSerializable(typeof(ApiEnvelope<AuthResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<EmailConfirmationResendResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<AuthUserDto>))]
[JsonSerializable(typeof(ApiEnvelope<AiTextResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<AiSummaryResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<AiTranslationResultDto>))]
[JsonSerializable(typeof(MailTranslationResult))]
[JsonSerializable(typeof(ApiEnvelope<CheckoutSessionResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<CustomerPortalResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<BillingStatusResultDto>))]
[JsonSerializable(typeof(RedeemStorePurchaseRequest))]
[JsonSerializable(typeof(ApiEnvelope<StoreCollectionsIdTicketResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<StorePurchaseRedeemResultDto>))]
[JsonSerializable(typeof(RedeemAppStoreTransactionsRequest))]
[JsonSerializable(typeof(ApiEnvelope<AppStoreRedeemResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<AiUsageStatusDto>))]
[JsonSerializable(typeof(ApiEnvelope<RelayTokenDto>))]
[JsonSerializable(typeof(RelayDeviceChallengeRequest))]
[JsonSerializable(typeof(ApiEnvelope<RelayDeviceChallengeDto>))]
[JsonSerializable(typeof(RegisterRelayDeviceRequest))]
[JsonSerializable(typeof(ApiEnvelope<RelayDeviceDto>))]
[JsonSerializable(typeof(ApiEnvelope<RelayDeviceListDto>))]
[JsonSerializable(typeof(ApiEnvelope<UserMailboxSyncListDto>))]
[JsonSerializable(typeof(ApiEnvelope<UserSyncSnapshotStatusDto>))]
[JsonSerializable(typeof(ApiEnvelope<JsonElement>))]
[JsonSerializable(typeof(ReplaceUserMailboxesRequestDto))]
[JsonSerializable(typeof(List<UserMailboxSyncItemDto>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ApiEnvelope<IntelligenceTransportKeyDto>))]
[JsonSerializable(typeof(ApiEnvelope<AnalyzeMailResponseDto>))]
[JsonSerializable(typeof(MailClassificationArtifactDto))]
[JsonSerializable(typeof(MailEnrichmentArtifactDto))]
[JsonSerializable(typeof(MailSmartAction))]
[JsonSerializable(typeof(MailArtifactIdentityDto))]
[JsonSerializable(typeof(MailIntelligenceFailureDto))]
[JsonSerializable(typeof(AnalyzeMailResponseDto))]
[JsonSerializable(typeof(MailIntelligenceUploadEnvelopeDto))]
[JsonSerializable(typeof(MailSmartLabel))]
[JsonSerializable(typeof(MailPriority))]
[JsonSerializable(typeof(IntelligenceConsentDto))]
[JsonSerializable(typeof(UpdateIntelligenceConsentRequest))]
[JsonSerializable(typeof(RevokeIntelligenceConsentRequest))]
[JsonSerializable(typeof(ApiEnvelope<IntelligenceConsentDto>))]
[JsonSerializable(typeof(AcceptAppPolicyRequest))]
[JsonSerializable(typeof(ApiEnvelope<AppPolicyAcceptanceDto>))]
[JsonSerializable(typeof(AssistantComposeRequest))]
[JsonSerializable(typeof(ApiEnvelope<AssistantComposeResult>))]
[JsonSerializable(typeof(ApiEnvelope<UserAgentBrainStatusDto>))]
[JsonSerializable(typeof(ApiEnvelope<OrganizationStateDto>))]
[JsonSerializable(typeof(OrganizationMemberIntelligenceDto))]
[JsonSerializable(typeof(OrganizationBillingNoticeDto))]
[JsonSerializable(typeof(ApiEnvelope<OrganizationTemplateListDto>))]
[JsonSerializable(typeof(ApiEnvelope<OrganizationDirectoryDto>))]
[JsonSerializable(typeof(OrganizationDeviceReportRequest))]
[JsonSerializable(typeof(OrganizationReportRequest))]
[JsonSerializable(typeof(ApiEnvelope<OrganizationReportResultDto>))]
[JsonSerializable(typeof(ApiEnvelope<List<OrganizationMemberReportDto>>))]
[JsonSerializable(typeof(BusinessSignInCodeRequest))]
[JsonSerializable(typeof(BusinessSignInVerifyRequest))]
[JsonSerializable(typeof(ApiEnvelope<BusinessSignInCodeDto>))]
[JsonSerializable(typeof(ApiEnvelope<JoinOrganizationResultDto>))]
internal sealed partial class WinoAccountApiJsonContext : JsonSerializerContext;

internal sealed record BusinessSignInCodeRequest(string Email);

internal sealed record BusinessSignInVerifyRequest(string Email, string Code);
