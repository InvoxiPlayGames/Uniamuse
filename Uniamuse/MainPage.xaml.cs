using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Windows.Devices.SmartCards;
using Pcsc;
using System.Threading.Tasks;
using Pcsc.Common;
using Windows.Networking.Proximity;
using System.Diagnostics;
using System.Threading;

namespace Uniamuse
{
    public sealed partial class MainPage : Page
    {
        private SmartCardReader cardReader = null;

        private SynchronizationContext context = null;

        public MainPage()
        {
            this.InitializeComponent();
            InfoBlock.Text = "";
        }

        async Task FatalError(string message, bool exit = true)
        {
            InfoBlock.Text += "ERROR:\n" + message + "\n---\n";
            await new ContentDialog
            {
                Content = message,
                PrimaryButtonText = "OK"
            }.ShowAsync();
            if (exit) Application.Current.Exit();
        }

        async Task ShowMessage(string message)
        {
            InfoBlock.Text += message + "\n---\n";
            await new ContentDialog
            {
                Content = message,
                PrimaryButtonText = "OK"
            }.ShowAsync();
        }

        void LogMessage(string message, bool line = true)
        {
            InfoBlock.Text += message + (line ? "\n---\n" : "\n");
        }

        protected async override void OnNavigatedTo(NavigationEventArgs e)
        {
            context = SynchronizationContext.Current;
            var deviceInfo = await SmartCardReaderUtils.GetFirstSmartCardReaderInfo(SmartCardReaderKind.Nfc);
            if (deviceInfo == null)
            {
                await FatalError("This device doesn't support NFC. Please make sure a reader is connected.");
                return;
            }
            InfoBlock.Text += $"Found card reader:\n{deviceInfo.Id}\n---\n";
            if (!deviceInfo.IsEnabled)
            {
                await FatalError("NFC is disabled on your device. The page to enable it will now open.", false);
                await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings-proximity:"));
                Application.Current.Exit();
                return;
            }
            if (cardReader == null)
            {
                cardReader = await SmartCardReader.FromIdAsync(deviceInfo.Id);
                cardReader.CardAdded += cardReader_CardAdded;
                cardReader.CardRemoved += cardReader_CardRemoved;
                InfoBlock.Text += $"Scanning with \"{cardReader.Name}\"\n---\n";
                // crap for Windows Phones which always have a fixed set of NFC chips
                // (TODO how does the emulator handle it?)
                if (Windows.Foundation.Metadata.ApiInformation.IsApiContractPresent("Windows.Phone.PhoneContract", 1))
                {
                    if (!cardReader.Name.Contains("PN547"))
                        InfoBlock.Text += $"NOTICE: Your phone may not support reading most arcade cards.\n---\n";
                }
            }
        }

        private async Task ShowMessageThread(string msg)
        {
            await Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, async () =>
            {
                await ShowMessage(msg);
            });
        }

        private async Task LogMessageThread(string msg)
        {
            await Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                LogMessage(msg, false);
            });
        }

        private void cardReader_CardRemoved(SmartCardReader sender, CardRemovedEventArgs args)
        {
            Debug.WriteLine("Card removed");
        }

        private string CardTypeToString(ScannedCard sc)
        {
            if (sc.Type == AmusementType.LegacyEAmuse)
                return $"AM.PASS / Legacy e-amuse ({sc.NFCType})";
            else if (sc.Type == AmusementType.AmusementIC)
                return $"Amusement IC ({sc.Vendor})";
            else if (sc.Type == AmusementType.MobileFeliCa)
                return "Mobile FeliCa";
            else if (sc.Type == AmusementType.OtherFeliCa)
                return "Other FeliCa";
            else if (sc.Type == AmusementType.LegacyAime)
                return "Legacy Aime";
            else if (sc.Type == AmusementType.LegacyBanapass)
                return "Legacy Banapassport";
            else if (sc.Type == AmusementType.LegacyNesica)
                return "Legacy NESiCA";
            return $"{sc.Type} ({sc.NFCType})";
        }

        private async void cardReader_CardAdded(SmartCardReader sender, CardAddedEventArgs args)
        {
            await LogMessageThread("Scanning card...");
            SmartCard card = args.SmartCard;
            using (SmartCardConnection conn = await card.ConnectAsync())
            {
                try
                {
                    ScannedCard sc = await ScanHandler.GetCardFromScan(card, conn);
                    if (sc != null)
                    {
                        string cardInfo = $"Type: {CardTypeToString(sc)}\n";
                        if (sc.Parsed == false)
                            cardInfo += $"Likely not a valid arcade card.\n";
                        if (sc.UniqueID != null) // MAYBE only show UID on card types where it's used (dont think aime uses it?)
                            cardInfo += $"Card UID: {BitConverter.ToString(sc.UniqueID).Replace("-", "")}\n";
                        if (sc.eamuseID != null)
                            cardInfo += $"e-amusement ID: {sc.eamuseID}\n";
                        if (sc.AccessCode != null) // AICC
                            cardInfo += $"Access Code: {sc.AccessCode}\n";
                        if (sc.AimeAccessCode != null) // Aime
                            cardInfo += $"Access Code: {sc.AimeAccessCode}\n";
                        if (sc.TaitoSerial != null)
                            cardInfo += $"NESiCA Serial: {sc.TaitoSerial}" + sc.TaitoPreamble == null ? "\n" : $" ({sc.TaitoPreamble})\n";
                        if (sc.Access0008 != null)
                            cardInfo += $"Private Server Code: {sc.Access0008}\n";
                        if (sc.NFCType == CardName.FeliCa)
                        {
                            cardInfo += "FeliCa Info: ";
                            // for legibility only print PMm and System Code if it's not AICC
                            if (sc.Type != AmusementType.AmusementIC)
                            {
                                if (sc.PMm != null)
                                    cardInfo += $"PMm({BitConverter.ToString(sc.PMm).Replace("-", "")}) ";
                                if (sc.SystemCode != null)
                                    cardInfo += $"System({BitConverter.ToString(sc.SystemCode).Replace("-", "")}) ";
                            }
                            if (sc.DFC != null)
                                cardInfo += $"DFC({BitConverter.ToString(sc.DFC).Replace("-", "")}) ";
                            if (sc.ArbitraryData != null)
                                cardInfo += $"ARB({BitConverter.ToString(sc.ArbitraryData).Replace("-", "")}) ";
                            cardInfo += "\n";
                        }
                        // bullshit to cut off trailing newline
                        if (cardInfo[cardInfo.Length - 1] == '\n')
                            cardInfo = cardInfo.Substring(0, cardInfo.Length - 1);
                        await ShowMessageThread(cardInfo);
                        Debug.WriteLine(cardInfo);
                    } else
                    {
                        Debug.WriteLine("ScannedCard was null");
                        await ShowMessageThread($"I'm afraid I'm not sure that's an arcade card.");
                    }
                } catch (Exception ex)
                {
                    await ShowMessageThread($"Exception scanning card:\n{ex.Message}");
                    Debug.WriteLine($"Exception scanning card: {ex.Message}");
                    Debug.WriteLine(ex.StackTrace);
                }
            }
        }
    }
}
