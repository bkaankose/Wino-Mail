using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Contacts;

namespace Wino.Core.Domain.Interfaces;

public interface IContactVCardExporter
{
    /// <summary>
    /// Writes the stored contacts as vCard 3.0, one card after the other in the given order.
    /// Returns null when none of them is stored any more.
    /// </summary>
    Task<ContactVCardFile> ExportAsync(IEnumerable<Guid> contactIds);
}
