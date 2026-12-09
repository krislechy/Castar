using System.Text;

namespace Castar.Backend.Features.Shared;

internal static class CategoryKeys
{
    internal static string NormalizeCategoryKeyPart(string? text) => string.IsNullOrWhiteSpace(text) ? "" : string.Join(' ', text.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
