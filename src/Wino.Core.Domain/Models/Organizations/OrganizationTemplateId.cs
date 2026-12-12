using System;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// Local email template ids for the organization's shared templates: a fixed 8-byte marker followed by the last 8 bytes
/// of the server id. The marker lets the app recognize, replace and remove them without a stored list.
/// </summary>
public static class OrganizationTemplateId
{
    private static readonly byte[] Marker = [0x57, 0x49, 0x4E, 0x4F, 0x42, 0x49, 0x5A, 0x31];

    public static Guid For(Guid serverTemplateId)
    {
        var source = serverTemplateId.ToByteArray();
        var bytes = new byte[16];
        Array.Copy(Marker, 0, bytes, 0, 8);
        Array.Copy(source, 8, bytes, 8, 8);
        return new Guid(bytes);
    }

    /// <summary>"From your organization" for a shared template; empty for the user's own.</summary>
    public static string Label(Guid templateId)
        => IsOrganizationTemplate(templateId) ? Translator.Business_Template_FromYourOrganization : string.Empty;

    public static bool IsOrganizationTemplate(Guid templateId)
    {
        var bytes = templateId.ToByteArray();
        for (var i = 0; i < Marker.Length; i++)
        {
            if (bytes[i] != Marker[i])
                return false;
        }

        return true;
    }
}
