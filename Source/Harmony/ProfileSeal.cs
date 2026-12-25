#if NET
using System;
using System.IO;
using System.Security.Cryptography;

namespace RimWorldLoadingOptimizer
{
    internal static class ProfileSeal
    {
        private const string Extension = ".sha256";

        public static bool Open(string profile)
        {
            try
            {
                var seal = profile + Extension;
                var expected = File.Exists(seal) ? File.ReadAllText(seal) : null;
                File.Delete(seal);
                if (File.Exists(profile) && Hash(profile) != expected)
                {
                    File.Delete(profile);
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void Close(string profile, DateTime writtenSince)
        {
            try
            {
                if (File.Exists(profile) && File.GetLastWriteTimeUtc(profile) >= writtenSince)
                {
                    File.WriteAllText(profile + Extension, Hash(profile));
                }
            }
            catch (Exception)
            {
            }
        }

        private static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
    }
}
#endif
