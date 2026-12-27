using System;
using Wino.Tuval.Primitives;

namespace Wino.Mail.Rendering;

/// <summary>The sender's picture of a reply row: an encoded image, or the initials on a colour while there is none.</summary>
public sealed record ReplyPicture(string Initials, Rgba Color, ReadOnlyMemory<byte> Image);
