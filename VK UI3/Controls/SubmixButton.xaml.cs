using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using MusicX.Core.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using VK_UI3.Helpers.Animations;
using VK_UI3.VKs.IVK;

namespace VK_UI3.Controls
{
    /// <summary>
    /// Кнопка подмикса VK Микса (например, «Активно и ещё 2», «Рок», «Работа»).
    /// Отображает иконку микса и запускает поток с указанными <c>mix_options</c>.
    /// </summary>
    public sealed partial class SubmixButton : UserControl
    {
        private AnimationsChangeImage animationsChangeImage;
        private MusicX.Core.Models.Button submixButton;

        public SubmixButton()
        {
            this.InitializeComponent();
            animationsChangeImage = new AnimationsChangeImage(submixImage, this.DispatcherQueue);
            DataContextChanged += SubmixButton_DataContextChanged;
        }

        private void SubmixButton_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (DataContext is not MusicX.Core.Models.Button button) return;
            if (submixButton == button) return;

            submixButton = button;

            submixTitle.Text = button.Title;
            submixImage.Source = null;

            // Иконка подмикса: берём самое крупное изображение из набора.
            var iconUrl = button.Images is { Count: > 0 }
                ? button.Images.OrderByDescending(i => i.Width).First().Url
                : null;

            if (!string.IsNullOrEmpty(iconUrl))
                animationsChangeImage.ChangeImageWithAnimation(iconUrl);
        }

        private void Root_PointerEntered(object sender, PointerRoutedEventArgs e)
        {
            HideAnimation.Pause();
            ShowAnimation.Begin();
        }

        private void Root_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            ShowAnimation.Pause();
            HideAnimation.Begin();
        }

        private void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (submixButton == null) return;

            var mixId = string.IsNullOrEmpty(submixButton.MixId) ? "common" : submixButton.MixId;
            var options = ParseOptions(submixButton.MixOptions);

            new MixAudio(
                new MixOptions(
                    Id: mixId,
                    Options: options,
                    EntityId: string.IsNullOrEmpty(submixButton.EntityId) ? null : submixButton.EntityId),
                this.DispatcherQueue);
        }

        /// <summary>
        /// Разбирает строку <c>mix_options</c> (JSON) в словарь опций микса.
        /// </summary>
        private static ImmutableDictionary<string, ImmutableArray<string>> ParseOptions(string mixOptions)
        {
            if (string.IsNullOrWhiteSpace(mixOptions)) return null;

            try
            {
                var data = JsonConvert.DeserializeObject<Dictionary<string, List<string>>>(mixOptions);
                if (data == null || data.Count == 0) return null;

                var builder = ImmutableDictionary.CreateBuilder<string, ImmutableArray<string>>();
                foreach (var kvp in data)
                {
                    builder[kvp.Key] = kvp.Value.ToImmutableArray();
                }

                return builder.ToImmutable();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SubmixButton] Failed to parse mix_options '{mixOptions}': {ex.Message}");
                return null;
            }
        }
    }
}
