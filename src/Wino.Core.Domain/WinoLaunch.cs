#nullable enable
using System;

namespace Wino.Core.Domain;

public static class WinoLaunch
{
    /// <summary>
    /// The moment Plus and Pro went on sale; the API's <c>Billing:ProLaunchUtc</c> holds the same value. An Unlimited
    /// Accounts purchase made before it grants Pro, one made on or after it grants Plus. Null until it is set for the
    /// release, so until then every Unlimited Accounts purchase counts as made before launch.
    /// </summary>
    public static readonly DateTimeOffset? ProLaunchUtc = null;
}
