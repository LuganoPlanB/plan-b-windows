// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Common;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PlanBDesktop.Application.Interfaces;

namespace PlanBDesktop.MenuBarExtensions
{
    public partial class Clock : UserControl
    {
        internal IMenuBar Host;

        private readonly ICommandService _commandService;
        private readonly Settings _settings;

        private DispatcherTimer _clock;

        public Clock(IMenuBar host, ICommandService commandService, Settings settings)
        {
            InitializeComponent();

            Host = host;

            _commandService = commandService;
            _settings = settings;
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            InitializeClock();
            AppearanceConfigurationState.Changed += AppearanceChanged;
        }

        private void AppearanceChanged(object sender, EventArgs args) => UpdateTextAndToolTip();
        internal int ActiveTimerCount => _clock?.IsEnabled == true ? 1 : 0;

        private void InitializeClock()
        {
            Stop();
            UpdateTextAndToolTip();

            // Create our timer for clock
            _clock = new DispatcherTimer(new TimeSpan(0, 0, 0, 0, 500), DispatcherPriority.Background, Clock_Tick, Dispatcher);
        }

        private void Clock_Tick(object sender, EventArgs args)
        {
            UpdateTextAndToolTip();
        }

        private void UpdateTextAndToolTip()
        {
            UpdateText();
            UpdateToolTip();
        }

        private void UpdateToolTip()
        {
            dateText.ToolTip = AppearanceConfiguration.RenderClock(DateTime.Now, AppearanceConfigurationState.Current.ClockDate, _settings.DateFormat, CultureInfo.CurrentCulture);
        }

        private void UpdateText()
        {
            dateText.Text = AppearanceConfiguration.RenderClock(DateTime.Now, AppearanceConfigurationState.Current.ClockFormat, _settings.TimeFormat, CultureInfo.CurrentCulture);
        }

        /// <summary>
        /// Formats a DateTime using standard .NET format strings with ISO week number support.
        /// Supports "W" for unpadded ISO week number and "WW" for zero-padded ISO week number.
        /// </summary>
        public static string FormatDateTimeWithIsoWeek(DateTime dateTime, string format)
        {
            return AppearanceConfiguration.RenderClock(dateTime, format, null, CultureInfo.CurrentCulture);
        }

        private void OpenTimeDateCPL(object sender, RoutedEventArgs e)
        {
            _commandService.InvokeCommand("OpenDateTimeControlPanel");
        }

        private void ClockMenuItem_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            monthCalendar.DisplayDate = DateTime.Now;
        }

        public void ToggleClockDisplay()
        {
            ClockMenuItem.IsSubmenuOpen = !ClockMenuItem.IsSubmenuOpen;
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            Stop();
        }
        internal void Stop()
        {
            AppearanceConfigurationState.Changed -= AppearanceChanged;
            if (_clock != null) { _clock.Stop(); _clock.Tick -= Clock_Tick; _clock = null; }
            ClockMenuItem.IsSubmenuOpen = false;
        }
        
        private static int GetIsoWeekNumber(DateTime date)
        {
#if NETCOREAPP
            return ISOWeek.GetWeekOfYear(date);
#else
            // ISO 8601 week number calculation for older .NET versions
            DayOfWeek day = CultureInfo.InvariantCulture.Calendar.GetDayOfWeek(date);
            if (day >= DayOfWeek.Monday && day <= DayOfWeek.Wednesday)
            {
                date = date.AddDays(3);
            }

            return CultureInfo.InvariantCulture.Calendar
                .GetWeekOfYear(date, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
#endif
        }
    }
}
