using System;
using System.Collections.Generic;

namespace Castar.LocalAi;

public sealed record LocalAiCategory(Guid Id, string Name, IReadOnlyList<string>? Tags = null);
