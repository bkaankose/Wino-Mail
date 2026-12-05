# Wino.Providers.Outlook

Outlook and Microsoft 365 mailboxes over Microsoft Graph: the synchronizer for mail, calendar, contacts, To Do and mail filters, its change processor and error handlers, the Graph HTTP handlers, the push relay registration, and the MSAL authenticator with its token cache. It references `Wino.Core` only. Read [Wino.Core](../Wino.Core/AGENTS.md) first for the request pipeline and the provider registry.

## Hard stops

- **Client ids and sign-in.** The verified Entra app, the legacy app that only Windows keeps for accounts with a NULL `OutlookClientId`, and where client ids may live are hard rules under "Accounts, OAuth clients and signing" in the [root guidance](../../AGENTS.md). Never migrate an account to another client, and never change how `AccountSetupRunner` records `OutlookClientId`.
- **One way to build a Graph client.** Create every `GraphServiceClient` through `OutlookSynchronizer.CreateGraphClient`, which wraps the adapter in `GraphRequestAdapterWithoutBackingStore`. A client built on a plain adapter turns on change tracking for every client in the process: a property set to null is then sent as an explicit null, and a model serialized twice sends only its changes.
- **The official package only.** Outlook uses `Microsoft.Graph`. Add no generated client and no hand-written copy of a Graph model.
- **No other provider.** This project never references another `Wino.Providers.*` project, and nothing outside the hosts references this one.
- **Request bodies are part of the contract with the server.** Build every request through the official SDK request builders and their Kiota serialization (for example the move body is `{"destinationId": "..."}` from `Move.ToPostRequestInformation`). Compare a request before and after any change to how it is built.

## Always

- Register a service only Outlook needs in `AddOutlookProvider` ([Providers/OutlookProvider.cs](Providers/OutlookProvider.cs)). Describe a difference from other providers as a trait or a module member, never as a type check in shared code.
- Every file's namespace is `Wino.Providers.Outlook` plus its folder path.
- `MsalLogForwarding` stays in `Wino.Authentication`, because the platform sign-in hosts use it. The interactive part of sign-in is each platform's `IOutlookAuthenticationHost`.
- Keep JSON source-generated; the Windows app is Native AOT.

## Shared mailboxes

Other mailboxes the user can open are added to the account by address (`SharedMailbox`) and stored as folders with `MailboxAddress` set. Graph reaches them only as `/users/{address}/...`.

- **Every mail and mail folder request goes through the route.** Build it with the `Me` request builders and pass it through `OutlookMailboxRoute.ToMailbox` (or `InMailbox`, `SendInMailboxAsync`, `SendStreamInMailboxAsync`, `SendNoContentInMailboxAsync` in the synchronizer) with the address of the folder the request concerns (`MailboxOf(folder)` or `MailboxOf(mail)`). A null address leaves the request exactly as it was. Never send an id from a shared mailbox to `/me`: Exchange answers with a foreign-mailbox error, and the own-mailbox cleanup for that error must never see a shared folder.
- **Never routed:** profile, photo, aliases, master categories, `inferenceClassification` overrides, Focused Inbox moves, `sendMail`, automatic replies, mail rules, calendar, contacts, To Do and the push relay. Graph cannot reach another mailbox's categories, settings or rules, and cannot list which mailboxes the user may open.
- **No push.** Delegated subscriptions do not work on another mailbox, so shared mailboxes are polled with delta: their folder tree after the account's own folders on every synchronization (`SynchronizeSharedMailboxFoldersAsync`), their Inbox with the account's Inbox, every enabled folder on a full synchronization.
- **Lost access is not a sign-in failure.** A 403 or 404 from a shared mailbox never reaches the error handlers, which flag the account for a new sign-in on a 403. The mailbox keeps its local data, is logged when its state changes, and is skipped for the rest of the round.
- **Drafts.** A reply, reply all or forward of shared mail is drafted in that mailbox's Drafts and created, updated, sent and deleted there. A new mail always starts in the signed-in mailbox, also when it is sent from a shared mailbox's address. Graph refuses `createUploadSession` for attachments outside the signed-in mailbox with delegated permissions, so a large attachment on a shared draft fails the send with `SharedMailbox_LargeAttachmentNotSupported`.

## Running a change

Scripts cannot sign in to an Outlook mailbox unattended, so a full synchronization cannot run from a script. The owner signs in to a real Exchange Online mailbox in the app for a live check. From a script:

- Check how a request is built without a token. The synchronizer's request builders can be called from a script through [Wino.Hosting](../Wino.Hosting/AGENTS.md): build the request before and after your change and compare the URL, headers and body.
- Check response handling by parsing a Graph-shaped JSON document through the same mapping code the synchronizer uses.
- Report "synchronization against a real Outlook mailbox pending".

## Performance

| Limit | Value | Where |
| --- | --- | --- |
| Graph batch | 20 requests | `OutlookSynchronizer.cs` |
| Attachment upload chunk | 320 KB | `OutlookSynchronizer.cs` |

Graph throttles per mailbox. `GraphRateLimitHandler` honors the server's retry delay; do not retry around it.
