using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Uniamuse
{
    // https://sega.bsnk.me/allnet/access_codes/classic/
    public class AimeAccessCode
    {
        public int Prefix;
        public ulong Serial;
        public int OriginalDigest;

        // parses an access code from a BCD encoded block of data
        public static AimeAccessCode FromBCD(byte[] bcd_data)
        {
            AimeAccessCode accessCode = new AimeAccessCode();
            accessCode.Prefix = (int)AICCUtils.DecodeBCD(bcd_data, 0, 5);
            accessCode.Serial = AICCUtils.DecodeBCD(bcd_data, 5, 8);
            accessCode.OriginalDigest = (int)AICCUtils.DecodeBCD(bcd_data, 13, 7);
            return accessCode;
        }

        public override string ToString()
        {
            // TODO validate digest
            string builtStr = Prefix.ToString("D5") + Serial.ToString("D8") + OriginalDigest.ToString("D7");
            if (builtStr.Length != 20)
                throw new Exception("Failed to build string for access code!");
            return builtStr;
        }
    }

    // this is for community servers that generate an Access Code based off IDm for non-AICC codes
    // also known as "0008" codes
    // official servers do NOT use this, mobile FeliCa and Suica get "01035" codes
    public class AimeFeliCaCode
    {
        public byte[] IDm;

        public static AimeFeliCaCode FromIDm(byte[] idm)
        {
            AimeFeliCaCode code = new AimeFeliCaCode();
            code.IDm = idm;
            return code;
        }

        public override string ToString()
        {
            ulong idmBE = BitConverter.ToUInt64(IDm.Reverse().ToArray(), 0);
            return idmBE.ToString("D20");
        }
    }
}
