#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Api.Contracts.Ai;
using Wino.Mail.Api.Contracts.Auth;
using Wino.Mail.Api.Contracts.Billing;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Api.Contracts.Store;
using Wino.Mail.Api.Contracts.Users;
using Wino.Mail.Api.Contracts.Assistant;
using Wino.Mail.Contracts.Intelligence;
using Wino.Mail.Contracts.Content;

namespace Wino.Core.Domain.Interfaces;

public interface IWinoAccountApiClient
{
    Task<WinoAccountApiResult<AuthResultDto>> RegisterWithProfileAsync(string email, string password, string? displayName, CancellationToken cancellationToken = default)
        => RegisterAsync(email, password, cancellationToken);
    Task<ApiEnvelope<AuthUserDto>> UpdateProfileAsync(string? displayName, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
    Task<ApiEnvelope<AuthUserDto>> UploadAvatarAsync(byte[] payload, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
    Task<ApiEnvelope<AuthUserDto>> DeleteAvatarAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
    Task<(byte[] Payload, Guid Revision)?> GetAvatarAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>
    /// Opens the assistant interpret WebSocket (<c>GET /api/v2/assistant/interpret</c>) with the signed-in account's
    /// token, refreshing it once when the API rejects it. The caller owns the returned socket.
    /// </summary>
    Task<Models.Voice.VoiceConnectResult> ConnectAssistantAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>Writes text from the user's points (<c>POST /api/v2/assistant/compose</c>); only for composed content, with the hint of plan section 5.3.</summary>
    Task<ApiEnvelope<AssistantComposeResult>> ComposeAssistantAsync(AssistantComposeRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>Metadata of the stored encrypted agent brain, or null when the account has none.</summary>
    Task<UserAgentBrainStatusDto?> GetAgentBrainStatusAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>The stored encrypted agent brain bytes and revision, or null when the account has none.</summary>
    Task<WinoAgentBrainDownload?> GetAgentBrainAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>
    /// Uploads the encrypted agent brain. A non-null expected revision makes the write conditional (<c>If-Match</c>);
    /// a mismatch throws <see cref="WinoAgentBrainConflictException"/> with the server's revision.
    /// </summary>
    Task<UserAgentBrainStatusDto> PutAgentBrainAsync(byte[] payload, long? expectedRevision = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    Task DeleteAgentBrainAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>The signed-in user's Wino Business state (<c>GET api/v1/users/me/organization</c>): plan, entitlements, policies and company signature.</summary>
    Task<ApiEnvelope<Models.Organizations.OrganizationStateDto>> GetOrganizationStateAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>
    /// The same state, reporting this installation as <paramref name="clientDescriptor"/> (for example <c>windows/2.2.18.0</c>)
    /// so organization admins can see which members run which version. Nothing else is sent.
    /// </summary>
    Task<ApiEnvelope<Models.Organizations.OrganizationStateDto>> GetOrganizationStateAsync(string clientDescriptor, CancellationToken cancellationToken = default)
        => GetOrganizationStateAsync(cancellationToken);

    /// <summary>The organization's shared email templates (<c>GET api/v1/users/me/organization/templates</c>).</summary>
    Task<ApiEnvelope<Models.Organizations.OrganizationTemplateListDto>> GetOrganizationTemplatesAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>The organization's company directory (<c>GET api/v1/users/me/organization/directory</c>); empty while the directory is off.</summary>
    Task<ApiEnvelope<Models.Organizations.OrganizationDirectoryDto>> GetOrganizationDirectoryAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>
    /// Reports this installation's platform, version, applied policy revision, app lock state and the number of mail
    /// accounts outside the allowed domains (<c>POST api/v1/users/me/organization/device-report</c>).
    /// </summary>
    Task<Models.Organizations.OrganizationDeviceReportResult> PostOrganizationDeviceReportAsync(Models.Organizations.OrganizationDeviceReportRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(Models.Organizations.OrganizationDeviceReportResult.Failed);

    /// <summary>
    /// Files a report of suspicious mail with the user's organization (<c>POST api/v1/users/me/organization/reports</c>).
    /// Metadata only; the message text never leaves the device.
    /// </summary>
    Task<ApiEnvelope<Models.Organizations.OrganizationReportResultDto>> PostOrganizationReportAsync(Models.Organizations.OrganizationReportRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>The user's own last 20 reports with the organization's verdicts (<c>GET api/v1/users/me/organization/reports</c>).</summary>
    Task<ApiEnvelope<List<Models.Organizations.OrganizationMemberReportDto>>> GetOrganizationReportsAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>
    /// Anonymous: emails a work email sign-in code to <paramref name="email"/> (<c>POST api/v1/auth/business/code</c>).
    /// The answer is the same whether or not anyone uses the address.
    /// </summary>
    Task<Models.Organizations.BusinessSignInCodeResult> RequestBusinessSignInCodeAsync(string email, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>
    /// Anonymous: exchanges the code for the work email identity's tokens (<c>POST api/v1/auth/business/verify</c>). A wrong
    /// code carries <c>details.attemptsLeft</c>, a blocked address <c>details.blockedUntilUtc</c>.
    /// </summary>
    Task<WinoAccountApiResult<AuthResultDto>> VerifyBusinessSignInCodeAsync(string email, string code, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>Joins, or asks to join, the organization of the caller's verified domain (<c>POST api/v1/organizations/join</c>).</summary>
    Task<ApiEnvelope<Models.Organizations.JoinOrganizationResultDto>> JoinOrganizationAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>Withdraws the caller's pending request to join (<c>DELETE api/v1/organizations/join</c>).</summary>
    Task<ApiEnvelope<JsonElement>> CancelOrganizationJoinRequestAsync(CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>Accepts one of the caller's pending invitations (<c>POST api/v1/organizations/invites/{id}/accept</c>).</summary>
    Task<ApiEnvelope<Models.Organizations.OrganizationStateDto>> AcceptOrganizationInviteAsync(Guid inviteId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>The API this client talks to, for anonymous addresses such as organization logos; null when unknown.</summary>
    Uri? ApiBaseUri => null;

    Task<WinoAccountApiResult<AuthResultDto>> RegisterAsync(string email, string password, CancellationToken cancellationToken = default);
    Task<WinoAccountApiResult<AuthResultDto>> LoginAsync(string email, string password, CancellationToken cancellationToken = default);
    /// <summary>Native Sign in with Apple: the identity token and authorization code from AuthenticationServices; the name only on first authorization.</summary>
    Task<WinoAccountApiResult<AuthResultDto>> SignInWithAppleNativeAsync(string identityToken, string authorizationCode, string? givenName, string? familyName, CancellationToken cancellationToken = default);
    /// <summary>Native Google sign-in: an ID token issued to one of the Wino Accounts Google clients.</summary>
    Task<WinoAccountApiResult<AuthResultDto>> SignInWithGoogleNativeAsync(string idToken, CancellationToken cancellationToken = default);
    /// <summary>Finishes the browser flow with the completion code the API redirected to <see cref="Models.Accounts.WinoAccountExternalAuth.CallbackUri"/>.</summary>
    Task<WinoAccountApiResult<AuthResultDto>> CompleteExternalSignInAsync(string code, CancellationToken cancellationToken = default);
    /// <summary>The absolute address that starts the browser flow for <paramref name="provider"/> (see <see cref="Models.Accounts.WinoAccountExternalAuth.StartUri"/>).</summary>
    Uri GetExternalSignInAuthorizationUri(string provider);
    Task<WinoAccountApiResult<AuthResultDto>> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<EmailConfirmationResendResultDto>> ResendEmailConfirmationAsync(string endpoint, string ticket, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<JsonElement>> ForgotPasswordAsync(string email, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<JsonElement>> LogoutAsync(string refreshToken, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<AuthUserDto>> GetCurrentUserAsync(CancellationToken cancellationToken = default);
    /// <summary>
    /// Records that the signed-in Wino Account accepted app privacy policy <paramref name="version"/>
    /// (<c>POST api/v1/users/me/app-policy/accept</c>). Idempotent; <paramref name="source"/> is an
    /// <see cref="AppPolicyAcceptanceSources"/> value and <paramref name="platform"/> a relay platform value.
    /// </summary>
    Task<ApiEnvelope<AppPolicyAcceptanceDto>> AcceptAppPolicyAsync(int version, string source, string platform, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<AiSummaryResultDto>> SummarizeAsync(IReadOnlyList<MailContentSegment> segments, string targetLanguage, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<AiTranslationResultDto>> TranslateAsync(IReadOnlyList<MailContentSegment> segments, string? sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default);
    /// <param name="context">A <see cref="RewriteContexts"/> value: reading a received message or composing a draft.</param>
    Task<ApiEnvelope<AiTextResultDto>> RewriteAsync(string html, string mode, string language, string context, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<CheckoutSessionResultDto>> CreateCheckoutSessionAsync(string productCode, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<CustomerPortalResultDto>> CreateCustomerPortalSessionAsync(CancellationToken cancellationToken = default);
    Task<ApiEnvelope<BillingStatusResultDto>> GetBillingStatusAsync(CancellationToken cancellationToken = default);
    Task<ApiEnvelope<StoreCollectionsIdTicketResultDto>> CreateStoreCollectionsIdTicketAsync(CancellationToken cancellationToken = default);
    /// <summary>Moves a Microsoft Store Unlimited Accounts purchase onto the signed-in Wino Account.</summary>
    /// <summary>Links every Wino add-on the Store user owns to the signed-in Wino Account.</summary>
    Task<ApiEnvelope<StorePurchaseRedeemResultDto>> RedeemStorePurchasesAsync(string storeIdKey, CancellationToken cancellationToken = default);
    /// <summary>
    /// Links App Store purchases to the signed-in Wino Account. Each item is a StoreKit 2 signed transaction
    /// (1 to 20). The server verifies them with Apple; a purchase already linked elsewhere stays there.
    /// </summary>
    Task<ApiEnvelope<AppStoreRedeemResultDto>> RedeemAppStoreTransactionsAsync(IReadOnlyList<string> signedTransactions, CancellationToken cancellationToken = default);
    Task<ApiEnvelope<AiUsageStatusDto>> GetAiUsageAsync(CancellationToken cancellationToken = default);
    /// <summary>
    /// Exchanges the Wino access token for a short-lived WinoRelay token (<c>POST /api/v1/relay/token</c>).
    /// A 503 answers with <see cref="Models.PushRelay.RelayApiErrorCodes.RelayUnavailable"/>.
    /// </summary>
    Task<ApiEnvelope<Models.PushRelay.RelayTokenDto>> CreateRelayTokenAsync(CancellationToken cancellationToken = default);
    /// <summary>Anonymous: a short-lived nonce for device registration (<c>POST api/v1/relay/devices/challenge</c>).</summary>
    Task<ApiEnvelope<Models.PushRelay.RelayDeviceChallengeDto>> CreateRelayDeviceChallengeAsync(string platform, CancellationToken cancellationToken = default);
    /// <summary>Anonymous: registers this install as a relay device and returns its credential (<c>POST api/v1/relay/devices</c>).</summary>
    Task<ApiEnvelope<Models.PushRelay.RelayDeviceDto>> RegisterRelayDeviceAsync(Models.PushRelay.RegisterRelayDeviceRequest request, CancellationToken cancellationToken = default);
    /// <summary>Device credential instead of a Wino Account: a relay token for the device subject.</summary>
    Task<ApiEnvelope<Models.PushRelay.RelayTokenDto>> CreateRelayTokenForDeviceAsync(Guid deviceId, string credential, Models.PushRelay.RelayDeviceAssertion? assertion, CancellationToken cancellationToken = default);
    /// <summary>Signed in: links the device (proven by its credential) to the signed-in Wino Account.</summary>
    Task<ApiEnvelope<Models.PushRelay.RelayDeviceDto>> LinkRelayDeviceAsync(Guid deviceId, string credential, Models.PushRelay.RelayDeviceAssertion? assertion, CancellationToken cancellationToken = default);
    /// <summary>Device credential: removes the Wino Account from the device; the device keeps working anonymously.</summary>
    Task<ApiEnvelope<Models.PushRelay.RelayDeviceDto>> UnlinkRelayDeviceAsync(Guid deviceId, string credential, Models.PushRelay.RelayDeviceAssertion? assertion, CancellationToken cancellationToken = default);
    /// <summary>Device credential: revokes the device itself (<c>DELETE api/v1/relay/devices/{id}</c>).</summary>
    Task<ApiEnvelope<JsonElement>> RevokeRelayDeviceAsync(Guid deviceId, string credential, Models.PushRelay.RelayDeviceAssertion? assertion, CancellationToken cancellationToken = default);
    /// <summary>Signed in: the devices linked to the Wino Account (<c>GET api/v1/relay/devices</c>).</summary>
    Task<ApiEnvelope<Models.PushRelay.RelayDeviceListDto>> GetRelayDevicesAsync(CancellationToken cancellationToken = default);
    /// <summary>The stored sync snapshot bytes and revision, or null when the account has none.</summary>
    Task<WinoSyncSnapshotDownload?> GetSyncSnapshotAsync(CancellationToken cancellationToken = default);
    /// <summary>Metadata for the stored sync snapshot without downloading its encrypted payload.</summary>
    Task<UserSyncSnapshotStatusDto?> GetSyncSnapshotStatusAsync(CancellationToken cancellationToken = default);
    /// <summary>Uploads the encrypted snapshot. A non-null expected revision makes the write conditional.</summary>
    Task<UserSyncSnapshotStatusDto> PutSyncSnapshotAsync(byte[] payload, long? expectedRevision = null, CancellationToken cancellationToken = default);
    Task<UserMailboxSyncListDto> GetMailboxesAsync(CancellationToken cancellationToken = default);
    Task ReplaceMailboxesAsync(ReplaceUserMailboxesRequestDto request, CancellationToken cancellationToken = default);
    // Mail intelligence. A batch is sent in one request and its results come back on the same
    // response; the server stores nothing.
    Task<IntelligenceTransportKeyDto> GetIntelligenceTransportKeyAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends one batch and yields the NDJSON frames of the response as they arrive. A refusal
    /// before the stream starts throws <see cref="Exceptions.WinoAccountApiException"/> with the
    /// API error code (and <c>RetryAfter</c> on a 429). Cancelling the token closes the request,
    /// which is how the batch is cancelled on the server.
    /// </summary>
    IAsyncEnumerable<MailIntelligenceStreamFrame> StreamMailIntelligenceAsync(
        Guid mailboxId, MailIntelligenceStreamRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a job an earlier build submitted with the v2 job protocol, so the server drops its
    /// blobs now instead of at expiry. Only the upgrade cleanup calls it; remove it once no
    /// installed build can still hold v2 job rows.
    /// </summary>
    Task DeleteLegacyMailIntelligenceJobAsync(Guid mailboxId, Guid jobId, CancellationToken cancellationToken = default);

    Task<AnalyzeMailResponseDto> AnalyzeMailAsync(
        Guid mailboxId, byte[] encryptedEnvelope, string language, CancellationToken cancellationToken = default);
    Task<IntelligenceConsentDto> GetIntelligenceConsentAsync(CancellationToken cancellationToken = default);
    Task<IntelligenceConsentDto> AcceptIntelligenceConsentAsync(string policyVersion, string source, CancellationToken cancellationToken = default);
    Task<IntelligenceConsentDto> RevokeIntelligenceConsentAsync(string source, CancellationToken cancellationToken = default);
}
