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
    public enum AmusementType
    {
        Unknown,
        AmusementIC,
        OtherFeliCa,
        MobileFeliCa,
        LegacyEAmuse, // also AM.PASS?
    }

    public class ScannedCard
    {
        public AmusementType Type;

        public CardName NFCType;
        public byte[] UniqueID; // IDm for FeliCa
        public string eamuseID; // calculated e-amusement ID

        // -- NFC PC/SC BS --
        public byte[] ATR;
        // -- end NFC PC/SC BS --

        // -- FeliCa unique stuff --
        // returned from Polling request
        public byte[] PMm;
        public byte[] SystemCode;
        // populated if S_PAD0 contains a valid access code
        public AICCAccessCode AccessCode;
        // returned from ID block
        public byte[] DFC;
        public byte[] ArbitraryData;
        // -- end FeliCa unique stuff --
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
                sc.UniqueID = await handler.GetUidAsync();
            }

            // determine whether we should bother reading S_PAD0 for an access code
            bool readSPAD0 = true; // default to always doing it if we don't have PMm
            if (sc.PMm != null)
            {
                readSPAD0 = sc.PMm[1] == 0xF1 || sc.PMm[1] == 0xF0; // FeliCa Lite or Lite-S
                if (sc.PMm[1] < 0x20) // Mobile FeliCa
                    sc.Type = AmusementType.MobileFeliCa;
            }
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
                    } catch (Exception ex)
                    {
                        Debug.WriteLine($"Exception decrypting access code: {ex.Message}");
                    }
                }
            }

            // read the ID block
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
            } catch(Exception ex)
            {
                Debug.WriteLine($"Exception reading the ID block: {ex.Message}");
            }

            try
            {
                sc.eamuseID = eamuseUtils.UIDtoEA(sc.UniqueID);
            } catch (Exception) { }

            return sc;
        }

        private async static Task<ScannedCard> HandleIso15693Card(IccDetection detect, Iso15693.AccessHandler handler)
        {
            ScannedCard sc = new ScannedCard();
            sc.Type = AmusementType.LegacyEAmuse;
            sc.NFCType = detect.PcscCardName;
            sc.ATR = detect.Atr;
            sc.UniqueID = (await handler.GetUidAsync()).Reverse().ToArray(); // ISO15693 card IDs are reversed
            try
            {
                sc.eamuseID = eamuseUtils.UIDtoEA(sc.UniqueID);
            } catch (Exception) { } // it is very unlikely an ISO15693 card would fail at this...
            return sc;
        }

        public async static Task<ScannedCard> GetCardFromScan(SmartCard card, SmartCardConnection conn)
        {
            // detect the type of NFC device presented
            IccDetection detect = new IccDetection(card, conn);
            await detect.DetectCardTypeAync();
            if (detect.PcscDeviceClass != DeviceClass.StorageClass)
                throw new Exception($"Device class was {detect.PcscDeviceClass}");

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
            else
            {
                // try our best to get *something*, it'll probably respond to GetUid
                var apduRes = await conn.TransceiveAsync(new Pcsc.GetUid());
                if (!apduRes.Succeeded)
                    throw new Exception($"{detect.PcscCardName} failed to respond a UID");
                var uid = apduRes.ResponseData;
                if (uid.Length != 8)
                {
                    Debug.WriteLine($"UID: {BitConverter.ToString(uid)}");
                    Debug.WriteLine($"Device: {detect.PcscCardName}");
                    return null;
                }
                ScannedCard sc = new ScannedCard();
                sc.Type = AmusementType.Unknown;
                sc.NFCType = detect.PcscCardName;
                sc.UniqueID = uid;
                try
                {
                    sc.eamuseID = eamuseUtils.UIDtoEA(uid);
                } catch (Exception) { } // ignore any exception here, that function can just fail
                sc.ATR = detect.Atr;
            }

            return null;
        }
    }
}
