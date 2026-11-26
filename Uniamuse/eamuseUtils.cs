using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Uniamuse
{
    public class eamuseUtils
    {
        private static string Characters = "0123456789ABCDEFGHJKLMNPRSTUWXYZ";
        private static byte[] OriginalDesKey = Encoding.ASCII.GetBytes("?I'llB2c.YouXXXeMeHaYpy!");
        // they multiply each byte in the key by 2. we could precompute, or use this annoying linq
        private static byte[] DesKey = OriginalDesKey.Select((x) => (byte)(x * 2)).ToArray();

        private static byte[] ID_Encrypt(byte[] buf)
        {
            // TODO we should make a global DES encryptor to save cpu
            TripleDES des = TripleDES.Create();
            des.Key = DesKey;
            des.IV = new byte[0x8];
            byte[] output = new byte[buf.Length];
            using (var enc = des.CreateEncryptor())
            {
                enc.TransformBlock(buf, 0, buf.Length, output, 0);
            }
            return output;
        }

        private static byte ID_Checksum(byte[] buf)
        {
            int checksum = 0;
            for (int i = 0; i < 15; i++)
                checksum += buf[i] * ((i % 3) + 1);
            while (checksum > 31)
                checksum = (checksum >> 5) + (checksum & 31);
            return (byte)checksum;
        }

        private static byte[] ID_Unpack5(byte[] buf)
        {
            // bottersnike's string-based hacky method in C#
            // TODO make this actually good and save cpu
            string unpacked = "";
            // convert all the bytes into bits
            for (int i = 0; i < buf.Length; i++)
                unpacked += Convert.ToString(buf[i], 2).PadLeft(8, '0');
            // right pad with zeroes if it isn't a multiple of 5
            if ((unpacked.Length % 5) != 0)
                unpacked = unpacked.PadRight(unpacked.Length + (unpacked.Length % 5), '0');
            // convert the bits back to bytes but by every 5 bits rather than 8
            byte[] output = new byte[unpacked.Length / 5];
            for (int i = 0; i < (unpacked.Length / 5); i++)
                output[i] = Convert.ToByte(unpacked.Substring(i * 5, 5), 2);
            return output;
        }

        // algorithm as documented on https://eamuse.bsnk.me/cardid.html
        public static string UIDtoEA(byte[] uid)
        {
            if (uid.Length != 8)
                throw new Exception("Invalid UID for eamusement card conversion!");

            // determine the card type:
            // E004 = legacy eamusement cards
            // 0xxx = FeliCa (02 is Mobile FeliCa, 01 is real card)
            // but sometimes FeliCa can have 0 not as the first nibble and the games are happy?
            byte card_type = (uid[0] == 0xE0 && uid[1] == 0x04) ? (byte)1 : (byte)2;

            // reverse, encrypt and un bit-pack the ID
            byte[] rev_uid = uid.Reverse().ToArray();
            byte[] enc_uid = ID_Encrypt(rev_uid);
            byte[] unpacked = ID_Unpack5(enc_uid);
            // copy the unpacked ID to a new buffer
            byte[] id_lookup = new byte[0x10];
            Buffer.BlockCopy(unpacked, 0, id_lookup, 0, unpacked.Length);
            // fill in the rest of the lookup buffer
            id_lookup[0] ^= card_type;
            id_lookup[13] = 1;
            for (int i = 0; i <= 13; i++)
                id_lookup[i + 1] ^= id_lookup[i];
            id_lookup[14] = card_type;
            id_lookup[15] = ID_Checksum(id_lookup);

            // convert it to a string
            string ea_id = "";
            for (int i = 0; i < id_lookup.Length; i++)
                ea_id += Characters[id_lookup[i]];
            return ea_id;
        }
    }
}
