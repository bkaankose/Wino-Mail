# OpenPGP

`IOpenPgpService` (`src/Wino.Services/Security/OpenPgp`) reads and writes OpenPGP mail and keeps the keys. The ViewModels hold the behavior, so another platform needs only its views.

## Reading

- PGP/MIME (encrypted, signed, both), the multipart/mixed form that Exchange makes of it, and an inline `-----BEGIN PGP MESSAGE-----` block. A clear-signed text is shown as it is and is not checked.
- Wino refuses a message without integrity protection and a message that was changed. MimeKit does not check this when it decrypts, so Wino decrypts with its own code on BouncyCastle.
- A signature is valid only when the key belongs to the From address. Other results: changed, unknown key, key of another address, key expired or revoked.
- A protected subject is shown in the open message. The message list keeps the outer subject.
- The decrypted text is not stored and not analysed. An attachment that the user opens is written to the message's folder, as with S/MIME.

## Sending

- Only with providers that send Wino's own MIME (`MailProviderTraits.SendsRawMime`): Gmail, IMAP and POP3. Outlook builds the message from fields, and Exchange was not checked.
- Encryption needs a key for every To and Cc address, and always includes the sender's own key. Bcc is refused, because an encrypted message shows its key ids. The subject is not encrypted.
- Send later is refused.
- The choice is kept in the draft header `X-Wino-OpenPgp`, which is removed before sending. A draft that will be encrypted is saved on the server encrypted to the sender only, without preview text. If Wino cannot open such a draft, the composer does not load it, because a save would replace it.
- A reply to an encrypted message starts with encryption on.

## Keys

- One public file and one protected private file for each key, in the `openpgp` folder of the app data. `ISecretProtector` protects the private key, so the user types a passphrase only for import and backup.
- New keys are Ed25519 with a Curve25519 encryption key. RSA and NIST keys can be imported.
- The keys are not part of Wino's backup and do not sync. Back up a private key from the settings page. The backup is encrypted with AES-256 and the highest passphrase hashing count of OpenPGP (`OpenPgpKeyBackup`), because BouncyCastle's own count is low. On macOS and Linux only the user can read the file.
