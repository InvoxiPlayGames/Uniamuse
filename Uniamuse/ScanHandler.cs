using Pcsc;
using Pcsc.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Devices.SmartCards;

namespace Uniamuse
{
    public enum AmusementVendor
    {
        Unknown,
        Konami,
        Sega,
        BandaiNamco,
        Taito,
        Andamiro
    }

    public enum AmusementType
    {
        Unknown,
        AmusementIC,
        OtherFeliCa,
        MobileFeliCa,
        LegacyEAmuse, // also AM.PASS?
        LegacyAime,
        LegacyBanapass,
        LegacyNesica,
    }

    public class ScannedCard
    {
        public AmusementType Type;
        public AmusementVendor Vendor;

        public CardName NFCType;
        public byte[] UniqueID; // IDm for FeliCa, UID for everything else

        public bool Parsed; // whether the card was parsed correctly

        // e-amusement
        public string eamuseID; // calculated e-amusement ID

        // NESiCA
        public string TaitoPreamble;
        public string TaitoSerial;

        // AiMe
        public AimeAccessCode AimeAccessCode;

        // -- NFC PC/SC BS --
        public byte[] ATR;
        // -- end NFC PC/SC BS --

        // -- FeliCa stuff --
        // returned from Polling request
        public byte[] PMm;
        public byte[] SystemCode;
        // returned from Lite/Lite-S ID block
        public byte[] DFC;
        public byte[] ArbitraryData;
        // populated if Lite/Lite-S S_PAD0 contains a valid access code
        public AICCAccessCode AccessCode; // AICC access code
        // generated from IDm for Aime private servers
        public AimeFeliCaCode Access0008;
        // -- end FeliCa stuff --
    }

    public class ScanHandler
    {
        private async static Task<ScannedCard> HandleFeliCaCard(IccDetection detect, Felica.AccessHandler handler)
        {
            ScannedCard sc = new ScannedCard();
            sc.Type = AmusementType.OtherFeliCa;
            sc.NFCType = detect.PcscCardName;
            sc.ATR = detect.Atr;

            // try to read the raw polling packet if the PC/SC device allows it
            try
            {
                byte[] felicaPolling = new byte[]
                {
                    0x00, // filled in later - length of the frame + length byte

                    0x00, // Polling
                    0xFF, 0xFF, // respond for all System Codes
                    0x01, // include System Code
                    0x00
                };
                felicaPolling[0] = (byte)felicaPolling.Length;
                byte[] pollResp = await handler.TransparentExchangeAsync(felicaPolling);
                if (pollResp[0] < 0x11 || pollResp[1] != 0x01)
                    throw new Exception("Invalid response to Polling request!");
                sc.UniqueID = pollResp.Skip(2).Take(0x8).ToArray(); // IDm
                sc.PMm = pollResp.Skip(2 + 0x8).Take(0x8).ToArray(); // PMm
                if (pollResp.Length >= 0x14)
                    sc.SystemCode = pollResp.Skip(2 + 0x10).Take(0x2).ToArray(); // System Code if we requested it + the device supports it
            } catch (Exception ex)
            {
                // failed :/ fall back to generic PC/SC GetUid
                Debug.WriteLine($"Exception reading FeliCa poll: {ex.Message}");
                sc.UniqueID = await handler.GetUidAsync(); // if this exceptions then we can't do much else
            }
            
            // eamuse games will accept a scan from every FeliCa card
            try
            {
                sc.eamuseID = eamuseUtils.UIDtoEA(sc.UniqueID);
            }
            catch (Exception) { }
            // sega private servers use an access code based off the IDm
            try
            {
                sc.Access0008 = AimeFeliCaCode.FromIDm(sc.UniqueID);
            }
            catch (Exception) { }

            // determine whether we should try to read the ID block (FeliCa Lite/Lite-S)
            bool readIDblock = false;
            if (sc.PMm != null)
            {
                if (sc.SystemCode != null) // if we have a system code of 88B4 it's Lite/Lite-S
                    readIDblock = sc.SystemCode[0] == 0x88 && sc.SystemCode[1] == 0xB4;
                else
                    readIDblock = sc.PMm[1] == 0xF1 || sc.PMm[1] == 0xF0; // Lite or Lite-S
                // may as well detect Mobile FeliCa here
                if (sc.PMm[1] < 0x20)
                    sc.Type = AmusementType.MobileFeliCa;
            }
            else if (sc.UniqueID[0] == 0x01 && sc.UniqueID[1] == 0x2E) // AICC prefix
            {
                readIDblock = true;
            }
            // read the ID block for Lite/Lite-S
            if (readIDblock)
            {
                try
                {
                    // service 0, unencrypted read-only data block
                    byte[] serviceList = new byte[2] { 0x0B, 0x00 };
                    // block 0x82
                    byte[] blockList = new byte[2] { 0x80, 0x82 };
                    byte[] id_block = await handler.ReadAsync(1, serviceList, 1, blockList);
                    // read the DFC and vendor arbitrary data from here
                    sc.DFC = id_block.Skip(0x8).Take(0x2).ToArray();
                    sc.ArbitraryData = id_block.Skip(0x8 + 0x2).Take(6).ToArray();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Exception reading the ID block: {ex.Message}");
                }
            }

            // determine whether we should bother reading S_PAD0 for an access code
            bool readSPAD0 = readIDblock; // default to always doing it if we were going to read the ID block
            if (sc.DFC != null)
            {
                // if we have the DFC then only bother reading S_PAD0 for AICC vendors
                readSPAD0 = false;
                if (sc.DFC[0] == 0x00)
                {
                    if (sc.DFC[1] == 0x78 || sc.DFC[1] == 0x68 || sc.DFC[1] == 0x2A || sc.DFC[1] == 0x3A || sc.DFC[1] == 0x79)
                        readSPAD0 = true;
                    // MAYBE read vendor from DFC?
                    // TODO for nesica DFC read taito serial from ARB
                }
            }
            // read the S_PAD0 for Amusement IC
            if (readSPAD0)
            {
                // try to read the S_PAD0
                byte[] spad0_data = null;
                try
                {
                    // service 0, unencrypted read-only data block
                    byte[] serviceList = new byte[2] { 0x0B, 0x00 };
                    // block 0x00
                    byte[] blockList = new byte[2] { 0x80, 0x00 };
                    spad0_data = await handler.ReadAsync(1, serviceList, 1, blockList);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Exception reading S_PAD0: {ex.Message}");
                }
                // if we got data (we should have?) then decrypt the access code out of it
                if (spad0_data != null)
                {
                    try
                    {
                        sc.AccessCode = AICCAccessCode.FromSPAD0(spad0_data);
                        sc.Type = AmusementType.AmusementIC; // if we have an access code it is definitely aic
                        // get vendor from access code
                        if (sc.AccessCode.CompanyCode == AICCVendor.Konami)
                            sc.Vendor = AmusementVendor.Konami;
                        else if (sc.AccessCode.CompanyCode == AICCVendor.SEGA || sc.AccessCode.CompanyCode == AICCVendor.SEGALimited)
                            sc.Vendor = AmusementVendor.Sega;
                        else if (sc.AccessCode.CompanyCode == AICCVendor.BandaiNamco)
                            sc.Vendor = AmusementVendor.BandaiNamco;
                        else if (sc.AccessCode.CompanyCode == AICCVendor.Taito)
                            sc.Vendor = AmusementVendor.Taito;
                    } catch (Exception ex)
                    {
                        Debug.WriteLine($"Exception decrypting access code: {ex.Message}");
                    }
                }
            }

            sc.Parsed = true;

            return sc;
        }

        private async static Task<ScannedCard> HandleIso15693Card(IccDetection detect, Iso15693.AccessHandler handler)
        {
            ScannedCard sc = new ScannedCard();
            sc.Type = AmusementType.Unknown;
            sc.NFCType = detect.PcscCardName;
            sc.ATR = detect.Atr;
            sc.UniqueID = (await handler.GetUidAsync()).Reverse().ToArray(); // ISO15693 card IDs are reversed

            // no way to verify between AM.PASS and eamuse, but unique ID is always E004
            if (sc.UniqueID.Length == 8 && sc.UniqueID[0] == 0xE0 && sc.UniqueID[1] == 0x04)
            {
                sc.Type = AmusementType.LegacyEAmuse;
                try
                {
                    sc.eamuseID = eamuseUtils.UIDtoEA(sc.UniqueID);
                }
                catch (Exception) { } // it is very unlikely an ISO15693 card would fail at this...
                sc.Parsed = true;
            }
            return sc;
        }

        private async static Task<ScannedCard> HandleMifareClassic1KCard(IccDetection detect, MifareStandard.AccessHandler handler)
        {
            ScannedCard sc = new ScannedCard();
            sc.Type = AmusementType.Unknown;
            sc.NFCType = detect.PcscCardName;
            sc.ATR = detect.Atr;
            sc.UniqueID = await handler.GetUidAsync();

            // try to read the card as an Aime
            byte[] aimeKey = Encoding.ASCII.GetBytes("WCCFv2");
            await handler.LoadKeyAsync(aimeKey);
            try
            {
                byte[] magicBlock = await handler.ReadAsync(1, GeneralAuthenticate.GeneralAuthenticateKeyType.PicoTagPassKeyB);
                byte[] accCodeBlock = await handler.ReadAsync(2, GeneralAuthenticate.GeneralAuthenticateKeyType.PicoTagPassKeyB);

                // validate that it's actually an aime
                byte[] magicBytes = Encoding.ASCII.GetBytes("SBSD");
                if (!magicBlock.Take(4).SequenceEqual(magicBytes))
                    throw new Exception("Invalid Aime magic bytes");

                sc.Type = AmusementType.LegacyAime;
                sc.Vendor = AmusementVendor.Sega;
                // read out the access code
                sc.AimeAccessCode = AimeAccessCode.FromBCD(accCodeBlock.Skip(6).Take(10).ToArray());
                sc.Parsed = true;
            } catch (Exception)
            {

            }

            // TODO handle banapass

            return sc;
        }

        private async static Task<ScannedCard> HandleMifareUltralightCard(IccDetection detect, MifareUltralight.AccessHandler handler)
        {
            ScannedCard sc = new ScannedCard();
            sc.Type = AmusementType.Unknown;
            sc.NFCType = detect.PcscCardName;
            sc.ATR = detect.Atr;
            sc.UniqueID = await handler.GetUidAsync();
            
            // TODO read first sector for other shit (OTP etc)
            byte[] sectorTwo = await handler.ReadAsync(4);
            byte[] sectorThree = await handler.ReadAsync(8);
            byte[] allSectors = sectorTwo.Concat(sectorThree).ToArray();

            // Taito card readers verify the start of the serial is 7020 so we also do
            byte[] codePrefix = Encoding.ASCII.GetBytes("7020");
            if (allSectors.Skip(4).Take(4).SequenceEqual(codePrefix))
            {
                sc.TaitoPreamble = Encoding.ASCII.GetString(allSectors.Take(4).ToArray());
                sc.TaitoSerial = Encoding.ASCII.GetString(allSectors.Skip(4).Take(16).ToArray());
                // TODO verify the serial is the right format (also the preamble?)
                sc.Type = AmusementType.LegacyNesica;
                sc.Vendor = AmusementVendor.Taito;
                sc.Parsed = true;
            }

            return sc;
        }

        public async static Task<ScannedCard> GetCardFromScan(SmartCard card, SmartCardConnection conn)
        {
            // detect the type of NFC device presented
            IccDetection detect = new IccDetection(card, conn);
            await detect.DetectCardTypeAync();
            if (detect.PcscDeviceClass != DeviceClass.StorageClass)
                throw new Exception($"Device class was {detect.PcscDeviceClass}, {detect.PcscCardName}");

            if (detect.PcscCardName == CardName.FeliCa)
            {
                // FeliCa of some kind (Amusement IC, Mobile FeliCa, Suica, ...)
                var felicaAccess = new Felica.AccessHandler(conn);
                return await HandleFeliCaCard(detect, felicaAccess);
            }
            else if (detect.PcscCardName == CardName.ICODESLI ||
                     detect.PcscCardName == CardName.ICODE1 ||
                     detect.PcscCardName == CardName.iCodeSL2)
            {
                // legacy e-amusement or AM.PASS
                var iso15693Access = new Iso15693.AccessHandler(conn);
                return await HandleIso15693Card(detect, iso15693Access);
            }
            else if (detect.PcscCardName == CardName.MifareStandard1K)
            {
                // legacy Aime or Banapass
                var mifareAccess = new MifareStandard.AccessHandler(conn);
                return await HandleMifareClassic1KCard(detect, mifareAccess);
            }
            else if (detect.PcscCardName == CardName.MifareUltralight) // TODO does UltralightEV1 work?
            {
                // legacy Nesica
                var mifareAccess = new MifareUltralight.AccessHandler(conn);
                return await HandleMifareUltralightCard(detect, mifareAccess);
            }
            else
            {
                // try our best to get *something*, it'll probably respond to GetUid
                var apduRes = await conn.TransceiveAsync(new Pcsc.GetUid());
                if (!apduRes.Succeeded)
                    throw new Exception($"{detect.PcscCardName} failed to respond a UID");
                var uid = apduRes.ResponseData;
                ScannedCard sc = new ScannedCard();
                sc.Type = AmusementType.Unknown;
                sc.NFCType = detect.PcscCardName;
                sc.UniqueID = uid;
                sc.ATR = detect.Atr;
                return sc;
            }

            return null;
        }
    }
}
