using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Security;

/// <summary>One checked signature. <paramref name="Key"/> is null when Wino does not have the public key.</summary>
public sealed record OpenPgpSignatureInfo(OpenPgpSignatureStatus Status, string KeyId, DateTime CreatedUtc, OpenPgpKeyInfo? Key);
