using System;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// The company signature row of each mail account has a fixed id derived from the account id, so every sync finds
/// and replaces the same row and a backup can tell it apart from the user's own signatures.
/// </summary>
public static class CompanySignatureId
{
    private static readonly byte[] Namespace = new Guid("6f1c2a4e-9b7d-4e35-a8c0-3d52b1e7f904").ToByteArray();

    public static Guid For(Guid mailAccountId)
    {
        var bytes = mailAccountId.ToByteArray();
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] ^= Namespace[i];

        return new Guid(bytes);
    }

    public static bool IsCompanySignature(Guid signatureId, Guid mailAccountId) => signatureId == For(mailAccountId);
}
