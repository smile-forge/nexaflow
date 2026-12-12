using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt;

namespace Nexaflow.IO.Documents;

/// <summary>The parts of a package a text holds: its styles and its settings where it has them, and its content.</summary>
public sealed record OdtTextParts(string? Styles, string Content, string? Settings);
