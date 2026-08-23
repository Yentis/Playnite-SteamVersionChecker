using System;

namespace SteamVersionChecker
{
    public static class Utils
    {
        public static byte[] FromHexString(String hex)
        {
            int charCount = hex.Length;
            byte[] bytes = new byte[charCount / 2];

            for (int i = 0; i < charCount; i += 2)
            {
                bytes[i / 2] = Convert.ToByte(hex.Substring(i, 2), 16);
            }

            return bytes;
        }

        public static string ToHexString(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "");
        }
    }
}
