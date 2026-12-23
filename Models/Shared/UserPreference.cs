using System;

namespace DocMgr.Models.Shared
{
    public class UserPreference
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public bool EnableToDoPopup { get; set; } = true;

        public bool EnableToDoBadge { get; set; } = true;

        public int ToDoRefreshSeconds { get; set; } = 15;

        public int ToDoTopN { get; set; } = 20;

        public bool MarkAllAsReadOnAcknowledge { get; set; } = true;

        /// <summary>界面色系键，默认雾灰。</summary>
        public string UiThemeKey { get; set; } = UiThemeKeys.Default;

        public DateTime UpdatedAt { get; set; }
    }
}