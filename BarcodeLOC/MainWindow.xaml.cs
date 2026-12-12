using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BarcodeLOC
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private const string WaPrefix = "KITWA";
        private const string InPrefix = "KITIN";

        private const int WildcardCount = 3;
        private const int MaxWildcardLength = 30;
        private static readonly string WildcardFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BarcodeLOC", "wildcards.json");

        private readonly string[] wildcards = new string[WildcardCount];
        private int wildcardIndex;

        public MainWindow()
        {
            InitializeComponent();
            WildcardInput.MaxLength = MaxWildcardLength;
            LoadWildcards();
            ShowWildcard();
            NumberInput.Focus();
        }

        private void NumberInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            string number = NumberInput.Text.Trim();

            if (number.Length == 0)
            {
                ClearBarcodes();
                StatusText.Text = "Enter a number to generate barcodes.";
                return;
            }

            string waValue = WaPrefix + number;
            string inValue = InPrefix + number;

            WaBarcode.Source = Code128.CreateImage(waValue);
            WaText.Text = waValue;
            InBarcode.Source = Code128.CreateImage(inValue);
            InText.Text = inValue;
            StatusText.Text = string.Empty;
        }

        private void ClearBarcodes()
        {
            WaBarcode.Source = null;
            InBarcode.Source = null;
            WaText.Text = WaPrefix;
            InText.Text = InPrefix;
        }

        // Only allow digits to be typed.
        private void NumberInput_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(char.IsAsciiDigit);
        }

        // Only allow digits to be pasted.
        private void NumberInput_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetData(typeof(string)) is not string text || !text.Trim().All(char.IsAsciiDigit))
                e.CancelCommand();
        }

        // ---------------- Wildcard barcodes ----------------

        private void ShowWildcard()
        {
            string value = wildcards[wildcardIndex];
            WildcardTitle.Text = $"Wildcard {wildcardIndex + 1}";

            if (value.Length == 0)
            {
                WildcardBarcode.Source = null;
                WildcardText.Text = "Click to set a value";
                WildcardText.Foreground = Brushes.Gray;
            }
            else
            {
                WildcardBarcode.Source = Code128.CreateImage(value);
                WildcardText.Text = value;
                WildcardText.Foreground = Brushes.Black;
            }

            WildcardDots.Text = string.Join("  ", Enumerable.Range(0, WildcardCount).Select(i => i == wildcardIndex ? "●" : "○"));
            WildcardPrev.IsEnabled = wildcardIndex > 0;
            WildcardNext.IsEnabled = wildcardIndex < WildcardCount - 1;
        }

        private bool IsEditingWildcard => WildcardEditor.Visibility == Visibility.Visible;

        private void WildcardPanel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (IsEditingWildcard) return;

            WildcardInput.Text = wildcards[wildcardIndex];
            WildcardError.Text = string.Empty;
            WildcardDisplay.Visibility = Visibility.Hidden; // hidden, not collapsed, so the panel keeps its size
            WildcardEditor.Visibility = Visibility.Visible;
            WildcardPanel.Cursor = Cursors.Arrow;
            WildcardPrev.IsEnabled = WildcardNext.IsEnabled = false;
            WildcardInput.Focus();
            WildcardInput.SelectAll();
        }

        private void EndWildcardEdit()
        {
            WildcardEditor.Visibility = Visibility.Collapsed;
            WildcardDisplay.Visibility = Visibility.Visible;
            WildcardPanel.Cursor = Cursors.Hand;
            ShowWildcard();
        }

        private void SaveCurrentWildcard()
        {
            string text = WildcardInput.Text.Trim();
            if (!Code128.IsEncodable(text))
            {
                WildcardError.Text = "Only standard keyboard characters are allowed (letters, numbers, spaces, symbols).";
                return;
            }

            wildcards[wildcardIndex] = text;
            SaveWildcards();
            EndWildcardEdit();
        }

        private void WildcardSave_Click(object sender, RoutedEventArgs e) => SaveCurrentWildcard();

        private void WildcardCancel_Click(object sender, RoutedEventArgs e) => EndWildcardEdit();

        private void WildcardClear_Click(object sender, RoutedEventArgs e)
        {
            wildcards[wildcardIndex] = string.Empty;
            SaveWildcards();
            EndWildcardEdit();
        }

        private void WildcardInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { SaveCurrentWildcard(); e.Handled = true; }
            else if (e.Key == Key.Escape) { EndWildcardEdit(); e.Handled = true; }
        }

        private void WildcardPrev_Click(object sender, RoutedEventArgs e)
        {
            if (wildcardIndex > 0) { wildcardIndex--; ShowWildcard(); }
        }

        private void WildcardNext_Click(object sender, RoutedEventArgs e)
        {
            if (wildcardIndex < WildcardCount - 1) { wildcardIndex++; ShowWildcard(); }
        }

        private void LoadWildcards()
        {
            Array.Fill(wildcards, string.Empty);
            try
            {
                if (!File.Exists(WildcardFile)) return;
                var saved = JsonSerializer.Deserialize<string[]>(File.ReadAllText(WildcardFile));
                if (saved == null) return;
                for (int i = 0; i < WildcardCount && i < saved.Length; i++)
                {
                    string value = saved[i] ?? string.Empty;
                    wildcards[i] = Code128.IsEncodable(value) ? value : string.Empty;
                }
            }
            catch (Exception)
            {
                // A missing or damaged file just means starting with empty wildcards.
            }
        }

        private void SaveWildcards()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(WildcardFile)!);
                File.WriteAllText(WildcardFile, JsonSerializer.Serialize(wildcards));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not save wildcards:\n{ex.Message}", "Barcode Creator",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
