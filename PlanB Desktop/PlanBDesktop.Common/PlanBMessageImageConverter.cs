// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlanBDesktop.Common
{
    /// <summary>
    /// Converts the specified PlanBMessageImage to an ImageSource to be bound to.
    /// </summary>
    [ValueConversion(typeof(PlanBMessageImage), typeof(ImageSource))]
    public class PlanBMessageImageConverter : IValueConverter
    {
        /// <summary>
        /// Converts the specified PlanBMessageImage value to an ImageSource.
        /// </summary>
        /// <param name="value">The PlanBMessageImage specified.</param>
        /// <param name="targetType">The target type to convert to.</param>
        /// <param name="parameter">The parameter for converter.</param>
        /// <param name="culture">The culture to convert for.</param>
        /// <returns>An image source representing the PlanBMessageImage.</returns>
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            PlanBMessageImage imageType = (PlanBMessageImage)value;
            BitmapImage retImage;

            switch (imageType)
            {
                case PlanBMessageImage.Error:
                    retImage = GetImage("Resources/dialogIconError.png");
                    break;
                case PlanBMessageImage.Information:
                    retImage = GetImage("Resources/dialogIconInformation.png");
                    break;
                case PlanBMessageImage.Warning:
                    retImage = GetImage("Resources/dialogIconWarning.png");
                    break;
                case PlanBMessageImage.LogOff:
                    retImage = GetImage("Resources/dialogIconLogOff.png");
                    break;
                case PlanBMessageImage.Restart:
                    retImage = GetImage("Resources/dialogIconRestart.png");
                    break;
                case PlanBMessageImage.ShutDown:
                    retImage = GetImage("Resources/dialogIconShutDown.png");
                    break;
                default:
                    retImage = GetDefaultImage();
                    break;
            }

            return retImage;
        }

        /// <summary>
        /// Not Implemented.
        /// </summary>
        /// <param name="value">The parameter is not used.</param>
        /// <param name="targetType">The parameter is not used.</param>
        /// <param name="parameter">The parameter is not used.</param>
        /// <param name="culture">The parameter is not used.</param>
        /// <returns>None, Not Implemented.</returns>
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Loads and returns the default bitmap image.
        /// </summary>
        /// <returns>The default Plan B Windows icon as a bitmap image.</returns>
        private BitmapImage GetDefaultImage()
        {
            return GetImage("Resources/dialogIconPlanB.png");
        }
        private BitmapImage GetImage(string uri)
        {
            BitmapImage bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(uri, UriKind.RelativeOrAbsolute);
            bi.EndInit();

            return bi;
        }
    }
}
