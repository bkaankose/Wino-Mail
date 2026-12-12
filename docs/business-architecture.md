# Wino Team and Wino Business in the Windows app

How the app learns an organization's state and applies its policies. Admin settings live only on the website (`/business` in Wino-Account-Web); the app enforces the organization state and edits none of it. It only joins: the work email sign-in, joining by domain, asking to join and accepting invitations (see "Work email identities and joining"). The API side is described in the API repository's `AGENTS.md` ("Business" sections), the website side in `src/lib/business` of the website repository.

## State

- **Source:** `GET api/v1/users/me/organization` (`WinoAccountApiClient.GetOrganizationStateAsync`). The server sends each member's effective policy: the organization's setting combined with any of the member's groups. The app never combines group policies itself.
- **Contracts:** hand-mirrored DTOs in `src/Wino.Core.Domain/Models/Organizations/OrganizationContracts.cs`. Move them into the `Wino.Mail.Contracts` package before shipping.
- **Tier and features:** the state carries `tier` (`Team` or `Business`, `OrganizationTiers`) and `features` (`OrganizationFeatures`: `domains`, `domainJoin`, `allowedAccountDomains`, `presets`, `groupPolicies`, `reportQueue`, `phishingPractice`, `deviceCompliance`, `securitySummary`, `exports`, `branding`, `accountControl`). Which of them an organization has is decided by the API; the app only reads the list. `OrganizationState.HasFeature` treats a missing or null list (an API older than tiers) as every feature and `[]` as none; a missing `tier` is a Business. `PlanDisplayName` ("Wino Team" or "Wino Business") names the plan in the Settings title (`SettingsTitle`, "Team and Business" without an organization), the overdue invoice texts, the policy change notice and the unlimited accounts subtitle. The API already leaves out the parts an organization does not have; the app also gates them itself: `RestrictAccountDomains` (`allowedAccountDomains`), `AccountPresets` (`presets`), `PolicyGroupNames` (`groupPolicies`), `IsReportPortalOn` (`reportQueue`), `SimulationLinkPrefix` and `PracticeNotice` (`phishingPractice`).
- **Snapshot:** `OrganizationState` (immutable). Every policy getter and helper (`IsExternalAddress`, `IsFlaggedSender`, `FindAccountPreset`, `ManagedSettings()`) reads it.
- **Holder:** `IOrganizationPolicyProvider` (`OrganizationPolicyProvider`). It raises `Changed` when the payload JSON differs.
- **Cache:** `organization-state.json` in the app data folder, written to a temporary file and then moved into place. Windows LocalSettings caps a value at 8 KB, so the state is never stored there. A failed write forgets the stored state, so an outdated one never loads.
- **Service:** `WinoOrganizationService` (`IWinoOrganizationService`). It is not an `IStartupInitializer`: it registers its sign-in and sign-out handlers in its constructor, so it must be resolved at start; `OrganizationShellCoordinator` does that. The holder loads the cache on first read, so policies apply before the network answers. On a change it sends `OrganizationStateChangedMessage` and runs the signature and template synchronizers.
- **Shell:** `OrganizationShellCoordinator` (`IOrganizationShellCoordinator`, `Wino.Mail.ViewModels/Organizations`, singleton) holds what every head's shell does: the first refresh (`StartAsync`), the activation refresh (`OnForeground`), the one-minute timer tick (`OnRefreshTimerTick`), `IsAppLockSetupRequired`, `ShouldPromptForAppLock`, the setup screen's sign-out, `RefreshManagedPreferences()` on every state change (on the UI thread, then `StateChanged`), and `TakeDueNotices()`, which returns the due `OrganizationNotice`s and marks them seen with the configuration keys `OrganizationAnnouncementSeenId`, `OrganizationWelcomeSeen`, `OrganizationReportVerdictSeen` and `OrganizationJoinOfferSeen`. It returns at once without a request when `IPlatformCapabilities.OrganizationSettings` is off or no Wino Account is signed in. A head owns only its timer, its lifecycle calls and how it shows the results: `ShellWindow` on Windows, `AppDelegate.Organization.cs` on the Mac, `LifecycleHooks` on iPhone and iPad, `OrganizationLifecycleHook` on Android and `OrganizationShellHook` on Linux. Windows, the Mac and Linux have the app lock; iPhone, iPad and Android report it as unsupported and the Business page hides its step.

## Work email identities and joining

- **Identity kind:** the state carries `accountKind` (`AccountKinds`: `Personal` or `Business`; missing means personal). A business identity is a separate Wino Account for a work email: it signs in with a code, has no password and no linked sign-in methods, and the API refuses it every personal purchase, redeem and Team start. `OrganizationState.IsBusinessIdentity` reads it. Which identity kind an organization accepts is the API's rule; it checks it when joining and filters `joinable` and `pendingInvites` the same way.
- **Sign-in:** `BusinessSignInDialog` over `BusinessSignInViewModel`. `IWinoAccountApiClient.RequestBusinessSignInCodeAsync` (`POST api/v1/auth/business/code`, anonymous, same answer for every address, `Retry-After` and `details.blockedUntilUtc` kept in `BusinessSignInCodeResult`) sends the code; `IWinoAccountProfileService.SignInWithBusinessCodeAsync` verifies it (`POST api/v1/auth/business/verify`) through the shared `SignInAsync`, so the session is persisted and announced like every other sign-in. A wrong code shows `details.attemptsLeft`; a blocked address shows until when and disables Sign in and Send a new code; the resend wait is counted down in memory.
- **One Wino Account:** the app holds one. When another account is stored and it isn't the same business identity signing in again, the dialog asks first (the replace step); `SignInWithBusinessCodeAsync` signs the previous account out (relay device, server session) only after the code is accepted, so a wrong code never costs the session.
- **After the code (contract §3.2):** the dialog reads the state again. A disabled member reads the disabled notice; a member closes the dialog and Settings goes to the Business page; otherwise the join step shows `joinable` (banner and logo, Join for `Auto`, Ask to join for `Request`, the waiting text and Cancel request while `requestStatus` is `Pending`, the B13 text and no button when `isFull`), then `pendingInvites` (logo, name, invited by, Join or the B13 text), or the B16 text with "Start a team" (`IWinoOrganizationService.TeamStartUri`). A read that fails offers Try again instead of guessing.
- **Joining:** `IWinoOrganizationService.JoinAsync`, `CancelJoinRequestAsync` and `AcceptInviteAsync` call `POST organizations/join`, `DELETE organizations/join` and `POST organizations/invites/{id}/accept`, then refresh the state only after the server confirmed. A failure shows the API's own message (`ORGANIZATION_FULL` carries the B13 text); nothing is queued or retried.
- **Branding:** `OrganizationState.BrandingImageUri` builds the anonymous `GET api/v1/organizations/{id}/branding/{kind}?v={revision}` address from `IWinoAccountApiClient.ApiBaseUri`; the dialog loads it into an `Image` directly. No revision means no image.
- **Business page:** the join offer and the pending invitations open the dialog on its join step (`ShowBusinessSignInDialogAsync(openAtJoinStep: true)`), and the signed-out card offers "Sign in with a work email". `accessDisabled` shows `BusinessAccessDisabledInfoBar` instead of the inactive notice; the API already sends such a member an inactive organization without policies or features, so nothing applies. A business identity sees no plan offers here and no purchase or redeem offers on the Wino Account page (`WinoAccountManagementPageViewModel.IsBusinessIdentity`).
- **Login dialog:** "Sign in with a work email" closes `WinoAccountLoginDialog` and `DialogService` opens the work email dialog, since WinUI shows one dialog at a time.

## Refresh

| When | What |
| --- | --- |
| Startup | Cached state applied |
| Shell window created | Refresh |
| Sign-in, profile update | Refresh |
| Window activation | Refresh when older than 15 minutes |
| While a window is open | The head's one-minute timer calls `OnRefreshTimerTick`, which refreshes when the state is older than 15 minutes and tries at most once per 15 minutes while refreshes fail |
| Business page opened | Forced refresh |
| Sign-out | Cleared |

A failed refresh keeps the cached state. Nothing is queued or retried.

## Where each policy is applied

| Policy | Hook |
| --- | --- |
| Wino Intelligence off | `WinoAccountIntelligenceSnapshotService` overrides the snapshot; the API refuses AI calls |
| Wino Intelligence provided by the organization | See "Wino Intelligence source" below |
| App lock required, Block until set | `AppLockPageViewModel`; the shell's prompt or the setup page at window creation (Windows, Mac, Linux) |
| Remote images, security baseline, data controls | Managed getters in `PreferencesService` (stored values stay, so leaving restores them) |
| External sender banner, flagged senders | `MailRenderingPageViewModel`; list icon in `MailListPageViewModel.Organization.cs`; toasts in `NotificationBuilder` |
| Confirm external recipients, footer | `ComposePageViewModel`, `NotificationResponseService`, `AgentPlanExecutor.Mail.cs`, `ScheduledSendDispatcher` (`OrganizationFooter.TryApply`) |
| Company signature, default signature | `CompanySignatureSynchronizer` |
| Shared templates | `OrganizationTemplateSynchronizer` |
| Allowed account domains | `AccountService.CreateAccountAsync`, profile updates, setup, restore |
| Backup block | `WinoAccountDataSyncService.ExportAsync`; the API refuses the upload |
| Directory, groups | `OrganizationDirectory` (memory only), `RecipientSuggestionService`, People |
| Safety tips | `MailRenderingPageViewModel.UpdateSenderSafetyAsync` with the pure `SenderSafetyCheck`, `LookalikeDomains` and `SenderAuthenticationResults` (topmost `Authentication-Results` only); first contact from `IMailService.GetSenderHistoryAsync` and contacts, off the UI thread |
| Link check, risky attachments | `MailRenderingPageViewModel.OpenLinkAsync` with `LinkSafetyCheck`; `CoreBaseViewModel.ConfirmExecutableAttachmentAsync` with `Constants.RiskyAttachmentExtensions` |
| Undo send always on, confirm large sends | Managed getters in `PreferencesService` (stored values stay); `ComposePageViewModel.ConfirmLargeSendAsync` |
| Account setup presets | `AccountSetupPageViewModel.Organization.cs`; `AccountRouteRequest.KnownImapServer` and `KnownExchangeEwsUrl` in `AccountRouteResolver` |

## Wino Intelligence source

- **Source:** an organization can provide Wino Intelligence to its members. The API reports it as `aiPack.source = "Organization"` (`OrganizationAiPackBillingSources.Organization`), with access and the organization's period, and it wins over a personal AI Pack. The member's state carries `intelligence { provided, hasPersonalPack, personalPackSource, allowanceResetsUtc }` (`OrganizationMemberIntelligenceDto`); members never see amounts or billing. The API tracks each member's allowance on its own. The organization AI policy (and a group policy that has one) can still turn it off; there is no per-member AI flag.
- **Entitlement:** `WinoIntelligenceEntitlementSnapshot.Evaluate` records `Source` and, for `QuotaExhausted`, a `QuotaReason` (Personal or Organization). The app follows the API's `AiUsageStatusDto.IsExhausted` as is: a used-up allowance stops Intelligence until the next monthly window, which starts from the organization's period start. An organization seat whose cached period ended is `Unavailable`, never `Expired`, so no Renew offer appears. When the organization state turns the seat on or off, `WinoAccountIntelligenceSnapshotService` fetches billing again instead of re-evaluating the cached status. Billing for an organization seat fetched after `CurrentPeriodEndUtc` (fresh, or cached with a later `BillingUpdatedAtUtc`) follows `HasAccess`: the API serves the seat until `OrganizationBillingCycleWorker` starts the next period.
- **Limits:** the API refuses with `AI_ORGANIZATION_LIMIT_REACHED` and the reason `allowance_used` in `X-Wino-Error-Reason` (`OrganizationAiLimitReasons.AllowanceUsed`, the only reason; the organization AI policy is a separate denial). `WinoAccountApiClient` keeps it in `WinoAccountApiException.ErrorReason`: from the header, else from the message (the analyze, summary, translation and rewrite envelopes). A refusal of the assistant socket before it opens carries the header too (`VoiceConnectResult.ErrorReason`). Streamed mail intelligence (error frames and failure items) and the assistant socket's error frames carry a `reason` property next to the error code, which `MailIntelligenceStreamReader` and `AssistantCommandService` read outside the contracts package's records. Every surface shows one message, `OrganizationIntelligenceTexts.AllowanceUsedUp`: "You've used this month's Wino Intelligence. It resets on {date}." with `OrganizationState.IntelligenceAllowanceResetsUtc` (Settings falls back to the usage's `ResetsAtUtc`), and without a date when neither is known. `WinoAccountApiErrorTranslator`, `MailIntelligenceCoordinator`, `WinoIntelligenceCoordinator`, the reader's Intelligence header, the assistant and `VoiceBubbleController` use it. They report the refusal to `IWinoAccountIntelligenceSnapshotService.ReportOrganizationLimit`, which keeps it in memory as `WinoIntelligenceEntitlementSnapshot.OrganizationLimitReason` (the usage status doesn't report it; a refusal without a reason counts as `allowance_used`) until the usage shows a later period, the organization's state changes or the account signs in or out. A spoken request refused on the socket (the Voice claim, after the Assistant claim passed before the upgrade) switches the bubble to typing with the request kept, like a used-up personal spoken allowance. `AI_QUOTA_EXCEEDED` ("resets on your renewal date") is never sent for an organization seat.
- **Pages:** `WinoAccountManagementPageViewModel` hides Buy, Renew and Manage subscription for an organization seat (`CanManageSubscription`). A member who also pays for a personal AI Pack (`intelligence.hasPersonalPack`) reads that it isn't used, and `intelligence.personalPackSource` (`Stripe` or `AppStore`) says where to manage it: an App Store pack points to the Apple Account's subscriptions and gets no Manage subscription button (the Stripe portal can't manage it); a Stripe pack keeps the button that opens the portal (`OrganizationIntelligenceTexts.PersonalPackManageHint`). A full allowance bar always shows as reached. `BusinessPageViewModel` says "Provided by {organization}" on the Intelligence card.
- **Organization status:** the API reports `active`, `past_due` or `canceled`. `past_due` stays serviceable: the API keeps `isActive: true`, so policies, the signature and the seat's entitlements all stay. Once `canceled`, the API sends `isActive: false` and no policies, `OrganizationState.IsActive` keeps everything off, and the Business page says the subscription isn't active. The app reads only `isActive`, never the status string, and mirrors no billing data beyond the overdue notice below: members never see billing, and admins manage it on the website. `pending` is no longer used.
- **Overdue invoice:** while the organization is `past_due`, the API adds `billingNotice { kind: "invoiceOverdue", dueUtc, invoiceUrl }` to the owner's and admins' state (from stored invoices, no Stripe call; `invoiceUrl` for the owner only; members always get null). `OrganizationState.OverdueInvoice` reads it only while the organization is active and the caller is an owner or admin, and `OverdueInvoiceUri` only for the owner and only https. `OrganizationBillingTexts` words it as the website's banner does. The Business page shows a persistent warning InfoBar (`BusinessOverdueInvoiceInfoBar`); the shell shows it once per app session through `TakeDueNotices` (`IWinoOrganizationService.IsOverdueInvoiceNoticeDue`, memory only, allowed again after a state without it). The owner's "Pay the invoice" opens the hosted invoice, else `BillingUri` (the website's `/business/billing`); an admin's "Open billing" opens `BillingUri`. It disappears with the next state refresh after the invoice is paid.

## Reports and practice

- **What leaves the device:** only when the member presses Report: sender address and name, subject, received time, SPF/DKIM/DMARC results as the member's server stamped them, link hosts (never paths), attachment names, the tips that fired, the reason, a SHA-256 of the Message-ID, and a practice token when a link starts with the state's `SimulationLinkPrefix`. Never the message text. The full message only reaches IT when the member also chooses "email the full message", as the existing .eml draft they send themselves.
- **Order:** `ReportToOrganizationAsync` posts first; the move to Junk and the .eml draft run only after the server confirms. A failure offers "Email IT instead"; nothing is queued or retried.
- **Verdict notice:** `OrganizationShellCoordinator.TakeDueNotices` compares `Reporting.LatestVerdictUtc` with a per-account setting; the first value seen for an account is only remembered.
- **Practice:** Wino never knows whether a practice email was opened; the teaching page records clicks, and a report carrying the token is credited instead of filed.

## Device report and notices

- **Device report:** only for organizations with `deviceCompliance`. Without it `OrganizationDeviceReporter` returns before building a request and clears `LastStatus`, and the Business page hides "This device" and names less in what admins can see. With it, it posts platform, version, applied revision, app lock state and the count of accounts outside the allowed domains after a refresh, an app lock change, or an account change. Mail, accounts and contacts are never sent. After a 429, every report is held for 24 hours.
- **Notices, memory only:** the policy change notice and the "Last change" line on the Business page (`PendingPolicyChange`, `LastPolicyChange`) are kept in memory only, as are the welcome notice and the offboarding offer's account list. The offboarding notice itself is kept in `organization-offboarding.json`.

## Add a policy switch

A new switch touches all three repositories:

1. **API:** the column, `OrganizationPolicyResolver.Settings`, the state and admin DTOs, `UpdatePoliciesAsync` with its audit phrase, the group policy keys and the category map.
2. **Website:** the policy catalog and copy, the policies route's allowed keys, and the mirrored types.
3. **App:**
   - `OrganizationContracts.cs` (`OrganizationPoliciesDto`)
   - an `OrganizationState` property, plus an entry in `ManagedSettings()` and `OrganizationManagedSettingKeys`
   - a name in `OrganizationPolicyNames`
   - the enforcement hook
   - a line in `BusinessPageViewModel.ApplyManagedAreas`
   - en_US strings
   - a feature map line
