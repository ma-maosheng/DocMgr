using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DocMgr.Models.YearlyArchive
{
    public static class ElectronicMediaCapacitySupport
    {
        public const string DefaultCapacityUnit = "GB";

        /// <summary>小于该容量（MB）时要求再次确认。对应 100GB。</summary>
        public const decimal CapacityUnitConfirmMinExclusiveMb = 100m * 1024m;

        /// <summary>大于该容量（MB）时要求再次确认。对应 100TB。</summary>
        public const decimal CapacityUnitConfirmMaxExclusiveMb = 100m * 1024m * 1024m;

        public static readonly IReadOnlyList<string> CapacityUnits = ["GB", "TB", "MB"];

        /// <summary>
        /// 容量能解析且小于 100GB 或大于 100TB 时，保存前须请用户再次确认单位。
        /// </summary>
        public static bool RequiresCapacityUnitConfirmation(string? capacityText)
        {
            decimal capacityMb = ParseCapacityTextToMb(capacityText);
            if (capacityMb <= 0)
            {
                return false;
            }

            return capacityMb < CapacityUnitConfirmMinExclusiveMb
                || capacityMb > CapacityUnitConfirmMaxExclusiveMb;
        }

        /// <summary>
        /// 生成单块硬盘容量单位核对提示。
        /// </summary>
        public static string BuildCapacityUnitConfirmationMessage(string? capacityText, string? diskCode)
        {
            decimal capacityMb = ParseCapacityTextToMb(capacityText);
            string capacity = string.IsNullOrWhiteSpace(capacityText) ? string.Empty : capacityText.Trim();
            string subject = string.IsNullOrWhiteSpace(diskCode)
                ? "当前硬盘容量"
                : $"硬盘 [{diskCode.Trim()}] 的容量";
            string reason = capacityMb > CapacityUnitConfirmMaxExclusiveMb
                ? "大于 100TB。若把 GB 误选成 TB，容量会被放大约一千倍。"
                : "小于 100GB。若把 GB 误选成 MB，容量会被缩小约一千倍。";
            return $"{subject}为 {capacity}，{reason}\n请再次核对数值和单位。\n\n确认无误并继续？";
        }

        /// <summary>
        /// 将容量文本解析为 MB（无法解析时返回 0）。
        /// </summary>
        public static decimal ParseCapacityTextToMb(string? capacityText)
        {
            if (string.IsNullOrWhiteSpace(capacityText))
            {
                return 0;
            }

            var match = Regex.Match(capacityText.Trim(), @"(?<value>\d+(\.\d+)?)\s*(?<unit>TB|T|GB|G|MB|M)", RegexOptions.IgnoreCase);
            if (!match.Success
                || !decimal.TryParse(match.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value))
            {
                return 0;
            }

            string unit = match.Groups["unit"].Value.ToUpperInvariant();
            return unit switch
            {
                "TB" or "T" => value * 1024m * 1024m,
                "GB" or "G" => value * 1024m,
                "MB" or "M" => value,
                _ => 0
            };
        }

        public static string FormatCapacityMb(decimal capacityMb)
        {
            if (capacityMb <= 0)
            {
                return "—";
            }

            if (capacityMb >= 1024m * 1024m)
            {
                return $"{capacityMb / (1024m * 1024m):0.##} TB";
            }

            if (capacityMb >= 1024m)
            {
                return $"{capacityMb / 1024m:0.##} GB";
            }

            return $"{capacityMb:0.##} MB";
        }

        public static bool TrySplitCapacityText(string? capacityText, out string value, out string unit)
        {
            value = string.Empty;
            unit = DefaultCapacityUnit;

            if (string.IsNullOrWhiteSpace(capacityText))
            {
                return false;
            }

            string trimmed = capacityText.Trim();
            var match = Regex.Match(trimmed, @"^(?<value>\d+(\.\d+)?)\s*(?<unit>TB|T|GB|G|MB|M)?$", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                value = match.Groups["value"].Value;
                unit = NormalizeCapacityUnit(match.Groups["unit"].Value);
                return true;
            }

            value = trimmed;
            return true;
        }

        public static string CombineCapacityText(string? value, string? unit)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            string trimmedValue = value.Trim();
            if (!Regex.IsMatch(trimmedValue, @"^\d+(\.\d+)?$"))
            {
                return trimmedValue;
            }

            return $"{trimmedValue} {NormalizeCapacityUnit(unit)}";
        }

        private static string NormalizeCapacityUnit(string? unit)
        {
            if (string.IsNullOrWhiteSpace(unit))
            {
                return DefaultCapacityUnit;
            }

            return unit.Trim().ToUpperInvariant() switch
            {
                "TB" or "T" => "TB",
                "GB" or "G" => "GB",
                "MB" or "M" => "MB",
                _ => DefaultCapacityUnit
            };
        }
    }
}
