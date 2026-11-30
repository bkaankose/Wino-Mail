#nullable enable
using System;
using System.Collections.Generic;
using HtmlAgilityPack;
using Wino.Mail.Contracts.Content;

namespace Wino.Services.ContentProcessing;

internal sealed record MailContentSegmentBinding(MailContentSegment Segment, HtmlNode Node, IReadOnlyDictionary<string, InlineBinding> InlineBindings);
