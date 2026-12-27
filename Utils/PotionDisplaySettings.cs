using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using STS2MultiPlayerPotionView.Data;
using STS2MultiPlayerPotionView.Data.Models;

namespace STS2MultiPlayerPotionView.Utils
{
    internal static class PotionDisplaySettings
    {
        private const float DefaultSlotSize = 24f;
        private const float BaseSeparation = 2f;

        public static Vector2 GetSlotSize()
        {
            var scale = Math.Clamp(GetSettings().ContentScale, ModSettings.MinContentScale,
                ModSettings.MaxContentScale);
            return Vector2.One * (DefaultSlotSize * (float)scale);
        }

        public static float GetSeparation()
        {
            var scale = Math.Clamp(GetSettings().ContentScale, ModSettings.MinContentScale,
                ModSettings.MaxContentScale);
            return Mathf.Max(BaseSeparation, Mathf.Round(BaseSeparation * Mathf.Sqrt((float)scale)));
        }

        public static Vector2 GetAutoOffset()
        {
            var slotSize = GetSlotSize();
            var y = -Mathf.Max(0f, (slotSize.Y - DefaultSlotSize) * 0.35f);
            return new(0f, y);
        }

        public static Vector2 GetUserOffset()
        {
            var settings = GetSettings();
            return new((float)settings.PositionOffsetX, (float)settings.PositionOffsetY);
        }

        public static float GetContainerHeight()
        {
            return GetSlotSize().Y + 8f;
        }

        public static float GetContentWidth(int count)
        {
            if (count <= 0)
                return 0f;
            var slotWidth = GetSlotSize().X;
            return count * slotWidth + (count - 1) * GetSeparation();
        }

        public static bool TryGetHighlightColor(PotionModel potion, out Color color)
        {
            using var candidateCache = new LazyNormalizedCandidates(potion);
            foreach (var rule in GetRules())
            {
                if (!MatchesValidatedRule(rule, potion, candidateCache))
                    continue;
                color = GetRuleColor(rule.ColorHex);
                return true;
            }

            color = default;
            return false;
        }

        public static RuleValidationResult ValidateRule(HighlightRuleEntry rule)
        {
            return rule.MatchMode switch
            {
                HighlightMatchMode.Regex => ValidateRegex(rule.Pattern),
                HighlightMatchMode.Template => ValidatePotionTemplate(rule),
                _ => string.IsNullOrWhiteSpace(rule.Pattern)
                    ? RuleValidationResult.Invalid("rule.validation.pattern_required")
                    : RuleValidationResult.Valid(),
            };
        }

        public static Color GetRuleColor(string? colorHex)
        {
            return TryParseHexColor(colorHex, out var parsed) ? parsed : GetDefaultHighlightColor();
        }

        public static Color GetDefaultHighlightColor()
        {
            return TryParseHexColor(GetSettings().HighlightColorHex, out var parsed)
                ? parsed
                : new(1f, 215f / 255f, 64f / 255f);
        }

        private static IEnumerable<HighlightRuleEntry> GetRules()
        {
            return GetSettings().HighlightRules.Where(rule => rule.Enabled);
        }

        private static bool MatchesValidatedRule(HighlightRuleEntry rule, PotionModel potion,
            LazyNormalizedCandidates candidates)
        {
            return rule.MatchMode switch
            {
                HighlightMatchMode.Regex => TryCreateRegex(rule.Pattern, out var regex, out _) &&
                                            candidates.Enumerate().Any(regex.IsMatch),
                HighlightMatchMode.Template => ValidatePotionTemplate(rule).IsValid &&
                                               MatchesTemplateRule(rule, potion, candidates),
                _ => !string.IsNullOrWhiteSpace(rule.Pattern) &&
                     MatchesText(candidates.Enumerate(), rule.Pattern),
            };
        }

        private static bool MatchesText(IEnumerable<string> candidates, string term)
        {
            string? normalizedTerm = null;
            foreach (var text in candidates)
            {
                normalizedTerm ??= NormalizeForMatch(term);
                if (text.Contains(normalizedTerm, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool MatchesTemplateRule(HighlightRuleEntry rule, PotionModel potion,
            LazyNormalizedCandidates candidates)
        {
            if (rule.Rarities.Count > 0)
            {
                var rarityText = potion.Rarity.ToString();
                if (!rule.Rarities.Any(rarity => string.Equals(rarity, rarityText, StringComparison.OrdinalIgnoreCase)))
                    return false;
            }

            if (rule.Usages.Count > 0)
            {
                var usageText = potion.Usage.ToString();
                if (!rule.Usages.Any(usage => string.Equals(usage, usageText, StringComparison.OrdinalIgnoreCase)))
                    return false;
            }

            if (rule.TargetTypes.Count > 0)
            {
                var targetTypeText = potion.TargetType.ToString();
                if (!rule.TargetTypes.Any(target =>
                        string.Equals(target, targetTypeText, StringComparison.OrdinalIgnoreCase)))
                    return false;
            }

            if (rule.RequireUsable.HasValue && potion.PassesCustomUsabilityCheck != rule.RequireUsable.Value)
                return false;
            if (rule.EffectTerms.Count <= 0) return true;
            return rule.EffectTerms.All(term => MatchesText(candidates.Enumerate(), term));
        }

        private static RuleValidationResult ValidateRegex(string pattern)
        {
            TryCreateRegex(pattern, out _, out var validation);
            return validation;
        }

        private static bool TryCreateRegex(string pattern, out Regex regex, out RuleValidationResult validation)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                regex = null!;
                validation = RuleValidationResult.Invalid("rule.validation.pattern_required");
                return false;
            }

            try
            {
                regex = new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                validation = RuleValidationResult.Valid();
                return true;
            }
            catch (ArgumentException ex)
            {
                regex = null!;
                validation = RuleValidationResult.Invalid("rule.validation.regex_invalid", ex.Message);
                return false;
            }
        }

        private static RuleValidationResult ValidatePotionTemplate(HighlightRuleEntry rule)
        {
            var hasCondition = rule.Rarities.Count > 0 || rule.Usages.Count > 0 || rule.TargetTypes.Count > 0 ||
                               rule.EffectTerms.Count > 0 || rule.RequireUsable.HasValue;
            return hasCondition
                ? RuleValidationResult.Valid()
                : RuleValidationResult.Invalid("rule.validation.template_required");
        }

        private static IEnumerable<string> GetNormalizedCandidates(PotionModel potion)
        {
            return potion.HoverTips
                .SelectMany(GetTexts)
                .Select(NormalizeForMatch)
                .Where(text => !string.IsNullOrWhiteSpace(text));
        }

        private static string NormalizeForMatch(string text)
        {
            var withoutBbCode = text.StripBbCode();
            var withoutHtml = NSearchBar.RemoveHtmlTags(withoutBbCode);
            return NSearchBar.Normalize(withoutHtml);
        }

        private static IEnumerable<string> GetTexts(IHoverTip hoverTip)
        {
            if (hoverTip is not HoverTip concrete) yield break;
            if (!string.IsNullOrWhiteSpace(concrete.Title))
                yield return concrete.Title;
            if (!string.IsNullOrWhiteSpace(concrete.Description))
                yield return concrete.Description;
        }

        private sealed class LazyNormalizedCandidates(PotionModel potion) : IDisposable
        {
            private List<string>? _cached;
            private IEnumerator<string>? _enumerator;
            private bool _completed;

            public IEnumerable<string> Enumerate()
            {
                if (_cached != null)
                    foreach (var text in _cached)
                        yield return text;

                if (_completed)
                    yield break;

                _cached ??= [];
                _enumerator ??= GetNormalizedCandidates(potion).GetEnumerator();
                while (_enumerator.MoveNext())
                {
                    var current = _enumerator.Current;
                    _cached.Add(current);
                    yield return current;
                }

                _completed = true;
                _enumerator.Dispose();
                _enumerator = null;
            }

            public void Dispose()
            {
                _enumerator?.Dispose();
                _enumerator = null;
            }
        }

        private static ModSettings GetSettings()
        {
            return ModDataStore.Get<ModSettings>(ModDataStore.SettingsKey);
        }

        private static bool TryParseHexColor(string? text, out Color color)
        {
            color = default;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var trimmed = text.Trim();
            if (!trimmed.StartsWith('#'))
                trimmed = $"#{trimmed}";

            var hex = trimmed[1..];
            if (hex.Length is not (3 or 4 or 6 or 8) || hex.Any(c => !Uri.IsHexDigit(c)))
                return false;
            if (hex.Length is 3 or 4)
                hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length == 6)
                hex += "FF";

            color = new(
                Convert.ToByte(hex[..2], 16) / 255f,
                Convert.ToByte(hex[2..4], 16) / 255f,
                Convert.ToByte(hex[4..6], 16) / 255f,
                Convert.ToByte(hex[6..8], 16) / 255f);
            return true;
        }
    }

    internal readonly record struct RuleValidationResult(bool IsValid, string LocalizationKey, string? Detail)
    {
        public static RuleValidationResult Valid()
        {
            return new(true, string.Empty, null);
        }

        public static RuleValidationResult Invalid(string localizationKey, string? detail = null)
        {
            return new(false, localizationKey, detail);
        }
    }
}
