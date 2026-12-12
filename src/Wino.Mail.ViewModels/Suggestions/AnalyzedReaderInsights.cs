#nullable enable
using System;
using System.Collections.Generic;
using Wino.AI;
using Wino.Core.Domain.Models.Reader;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>
/// What the reader found, with the local model's whole answer for the shown text. The reader asks the model once per
/// message; its dates underline the text and the same answer builds the reader's suggestions.
/// <paramref name="ReferenceLocal"/> is "now" for the model: the time the message was sent.
/// </summary>
public sealed record AnalyzedReaderInsights(
    IReadOnlyList<MailStructuredItem> StructuredData,
    IReadOnlyList<MailDetectedDate> Dates,
    TextAnalysis Analysis,
    DateTime ReferenceLocal) : MailReaderInsights(StructuredData, Dates);
