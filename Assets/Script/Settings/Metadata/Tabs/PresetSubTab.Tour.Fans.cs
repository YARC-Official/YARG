using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.Career;
using YARG.Localization;
using YARG.Settings.Types;

namespace YARG.Settings.Metadata
{
    /// <summary>
    /// Career editor fields for fans, venues and contracts (show: fan multiplier, city, venue name, contract)
    /// and the content warnings of <see cref="CareerValidation"/>. Built from the same stock
    /// setting rows as the other editor fields; no prefab of its own.
    /// </summary>
    public partial class TourPresetSubTab
    {
        private sealed class CareerChoiceSetting : DropdownSetting<int>
        {
            private readonly Func<int, string> _formatter;

            public CareerChoiceSetting(int value, Action<int> onChange, Func<int, string> formatter)
                : base(value, onChange, localizable: false)
            {
                _formatter = formatter;
            }

            public override string ValueToString(int value) => _formatter(value);
        }

        /// <summary>Fan multiplier, city, venue name and contract fields of the show editor.</summary>
        private IEnumerable<TourPresetPreviewBuilder.Field> ShowFanFields(TourShow show, bool editable,
            Action onInputBlur)
        {
            yield return new TourPresetPreviewBuilder.Field(FieldText("FanMultiplier"), new StringSetting(FormatNumber(show.FanMultiplier), value =>
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    show.FanMultiplier = null;
                }
                else if (TryParseNumber(value, out var multiplier) && multiplier >= 0f)
                {
                    show.FanMultiplier = multiplier;
                }
                else
                {
                    // Not a number: keep the saved value.
                    return;
                }

                Save();
            }), editable);

            yield return new TourPresetPreviewBuilder.Field(FieldText("City"), new StringSetting(show.City ?? string.Empty, value =>
            {
                show.City = string.IsNullOrWhiteSpace(value) ? null : value;
                Save();
            }), editable);

            yield return new TourPresetPreviewBuilder.Field(FieldText("VenueName"), new StringSetting(show.VenueName ?? string.Empty, value =>
            {
                show.VenueName = string.IsNullOrWhiteSpace(value) ? null : value;
                Save();
            }), editable);

            var contractType = new CareerEnumSetting<CareerContractType>(
                show.Contract?.Type ?? CareerContractType.None, value =>
                {
                    if (value == CareerContractType.None)
                    {
                        show.Contract = null;
                    }
                    else
                    {
                        show.Contract ??= new CareerContract { BonusPercent = DEFAULT_CONTRACT_BONUS };
                        SetContractType(show.Contract, value);
                    }

                    Save();
                    // The parameter's label, value and visibility depend on the type.
                    ShowEditShowDialog(show, onInputBlur, FieldText("ContractType"));
                }, FormatEnumValue);
            foreach (CareerContractType type in Enum.GetValues(typeof(CareerContractType)))
            {
                contractType.Add(type);
            }

            yield return new TourPresetPreviewBuilder.Field(FieldText("ContractType"), contractType, editable);

            foreach (var field in ContractDetailFields(show.Contract, editable))
            {
                yield return field;
            }
        }

        private const int DEFAULT_CONTRACT_BONUS = 25;

        private static void SetContractType(CareerContract contract, CareerContractType type)
        {
            contract.Type = type;
            if (!CareerValidation.ParameterInRange(type, contract.Parameter))
            {
                contract.Parameter = type switch
                {
                    CareerContractType.MinStars      => 4,
                    CareerContractType.MinAccuracy   => 90,
                    CareerContractType.FullCombo     => 1,
                    CareerContractType.MinDifficulty => 3,
                    CareerContractType.FullBand      => 2,
                    _                                => 0,
                };
            }
        }

        /// <summary>Parameter, fan bonus and text of an active contract (none for no contract).</summary>
        private IEnumerable<TourPresetPreviewBuilder.Field> ContractDetailFields(CareerContract contract,
            bool editable)
        {
            if (contract is not { IsActive: true })
            {
                yield break;
            }

            if (contract.Type != CareerContractType.NoFailOff)
            {
                yield return new TourPresetPreviewBuilder.Field(FieldText($"ContractParameter.{contract.Type}"),
                    new StringSetting(FormatNumber(contract.Parameter), value =>
                    {
                        if (TryParseNumber(value, out var parameter))
                        {
                            contract.Parameter = parameter;
                            Save();
                        }
                    }), editable);
            }

            yield return new TourPresetPreviewBuilder.Field(FieldText("ContractBonus"), new IntSetting(contract.BonusPercent, min: 0, max: 1000,
                onChange: value =>
                {
                    contract.BonusPercent = value;
                    Save();
                }), editable);

            yield return new TourPresetPreviewBuilder.Field(FieldText("ContractText"), new StringSetting(contract.Text ?? string.Empty, value =>
            {
                contract.Text = string.IsNullOrWhiteSpace(value) ? null : value;
                Save();
            }), editable);
        }

        /// <summary>Read-only warning rows for the show's content mistakes, shown first in its editor.</summary>
        private IEnumerable<TourPresetPreviewBuilder.Field> ShowWarningFields(TourShow show)
        {
            foreach (var issue in ShowIssues(show))
            {
                yield return new TourPresetPreviewBuilder.Field(FieldText("Warning"), new StringSetting(DescribeIssue(issue)), editable: false);
            }
        }

        /// <summary>" [!] ..." after the show's summary row when it has a content mistake.</summary>
        private string ShowWarningSummary(TourShow show)
        {
            var issue = ShowIssues(show).FirstOrDefault();
            return issue is null ? string.Empty : Localize.KeyFormat(TOUR_EDITOR_KEY + ".WarningSummary",
                DescribeIssue(issue));
        }

        private List<CareerIssue> ShowIssues(TourShow show)
        {
            if (_presetRef is null)
            {
                return new List<CareerIssue>();
            }

            var index = _presetRef.Shows.ToList().IndexOf(show);
            return CareerValidation.Validate(_presetRef).Where(issue => issue.ShowIndex == index).ToList();
        }

        private static string DescribeIssue(CareerIssue issue)
        {
            const string KEY = TOUR_EDITOR_KEY + ".Issue.";
            var text = issue.Type switch
            {
                CareerIssueType.UnreachableShow => Localize.KeyFormat(
                    KEY + "Unreachable." + issue.UnlockType,
                    issue.Required.ToString("N0"), issue.Available.ToString("N0")),
                CareerIssueType.NoFanSongs => Localize.KeyFormat(KEY + "NoFanSongs", issue.Required.ToString("N0")),
                CareerIssueType.ContractParameterOutOfRange => Localize.KeyFormat(KEY + "ContractParameter",
                    FormatNumber(issue.Value), Localize.Key(KEY + "Range." + issue.ContractType)),
                CareerIssueType.NegativeContractBonus => Localize.KeyFormat(KEY + "NegativeBonus",
                    FormatNumber(issue.Value)),
                CareerIssueType.NegativeFanMultiplier => Localize.KeyFormat(KEY + "NegativeMultiplier",
                    FormatNumber(issue.Value)),
                CareerIssueType.DuplicateSongId => Localize.Key(KEY + "DuplicateSongId"),
                CareerIssueType.DuplicateShowId => Localize.Key(KEY + "DuplicateShowId"),
                CareerIssueType.TourSetlistUnsupported => Localize.Key(KEY + "TourSetlist"),
                CareerIssueType.SongSpeedOutOfRange => Localize.KeyFormat(KEY + "SongSpeed", FormatNumber(issue.Value)),
                CareerIssueType.SetlistSizeOutOfRange => Localize.KeyFormat(KEY + "SetlistSize",
                    FormatNumber(issue.Value), issue.Available),
                CareerIssueType.EncoreNeverPlayed => Localize.Key(KEY + "EncoreNeverPlayed"),
                CareerIssueType.EncoreBarInvalid => Localize.KeyFormat(KEY + "EncoreBar", FormatNumber(issue.Value)),
                _ => issue.Type.ToString(),
            };

            return issue.SongIndex >= 0
                ? Localize.KeyFormat(KEY + "Song", issue.SongIndex + 1, text)
                : text;
        }

        private static string FormatNumber(float? value) =>
            value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        private static bool TryParseNumber(string text, out float value)
        {
            return float.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
                out value) && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
