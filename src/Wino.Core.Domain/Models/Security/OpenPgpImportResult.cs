using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Security;

public sealed record OpenPgpImportResult(OpenPgpImportStatus Status, IReadOnlyList<OpenPgpKeyInfo> Keys);
