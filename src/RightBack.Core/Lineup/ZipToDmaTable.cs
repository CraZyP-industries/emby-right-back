using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RightBack.Core.Lineup
{
    /// <summary>
    /// ZIP code -> DMA lookup. Loads the 3-column format (zip_code, dma_code, dma_description),
    /// tab or comma separated, with or without a header. Includes a small built-in starter table
    /// of sample ZIPs for major markets; drop in the full file for complete coverage.
    /// </summary>
    public sealed class ZipToDmaTable
    {
        private readonly Dictionary<string, DmaMarket> _byZip = new Dictionary<string, DmaMarket>(StringComparer.Ordinal);
        private readonly Dictionary<int, DmaMarket> _byDma = new Dictionary<int, DmaMarket>();

        public int Count => _byZip.Count;

        /// <summary>
        /// Starter sample ZIPs plus the bundled public-domain ZIP-to-market map when it is embedded.
        /// Starter rows win on duplicate ZIPs so existing sample lookups stay stable.
        /// </summary>
        public static ZipToDmaTable CreateDefault()
        {
            var t = CreateStarter();
            var bundled = StationHistoryCatalog.ReadResource(StationHistoryCatalog.ZipMapResourceName);
            if (!string.IsNullOrEmpty(bundled))
            {
                t.LoadText(bundled);
            }
            return t;
        }

        public static ZipToDmaTable CreateStarter()
        {
            var t = new ZipToDmaTable();
            // Representative sample ZIPs only, not full coverage.
            t.Add("10001", 501, "New York, NY");
            t.Add("10118", 501, "New York, NY");
            t.Add("11201", 501, "New York, NY");
            // Hudson Valley / Dutchess County (Wappingers Falls, Hopewell Junction, Poughkeepsie).
            t.Add("12590", 501, "New York, NY");
            t.Add("12533", 501, "New York, NY");
            t.Add("12601", 501, "New York, NY");
            t.Add("90001", 803, "Los Angeles, CA");
            t.Add("90028", 803, "Los Angeles, CA");
            t.Add("60601", 602, "Chicago, IL");
            t.Add("60614", 602, "Chicago, IL");
            t.Add("19102", 504, "Philadelphia, PA");
            t.Add("75201", 623, "Dallas-Ft. Worth, TX");
            t.Add("76102", 623, "Dallas-Ft. Worth, TX");
            t.Add("94102", 807, "San Francisco-Oakland-San Jose, CA");
            t.Add("20001", 511, "Washington, DC");
            t.Add("77002", 618, "Houston, TX");
            t.Add("02108", 506, "Boston, MA");
            t.Add("30303", 524, "Atlanta, GA");
            // Detroit (505): downtown / Midtown Detroit, the Comcast Detroit lineup ZIP (48224) and Farmington Hills.
            t.Add("48226", 505, "Detroit, MI");
            t.Add("48201", 505, "Detroit, MI");
            t.Add("48224", 505, "Detroit, MI");
            t.Add("48331", 505, "Detroit, MI");
            // Miami-Ft. Lauderdale (528): Miami, Miami Beach, Fort Lauderdale.
            t.Add("33101", 528, "Miami-Ft. Lauderdale, FL");
            t.Add("33131", 528, "Miami-Ft. Lauderdale, FL");
            t.Add("33139", 528, "Miami-Ft. Lauderdale, FL");
            t.Add("33301", 528, "Miami-Ft. Lauderdale, FL");
            // Markets with station lineups but no sample ZIP above still get names.
            t.NameDma(501, "New York, NY");
            return t;
        }

        public void Add(string zip, int dmaCode, string dmaName)
        {
            zip = NormalizeZip(zip);
            if (zip == null)
            {
                return;
            }
            DmaMarket market;
            if (!_byDma.TryGetValue(dmaCode, out market))
            {
                market = new DmaMarket(dmaCode, dmaName);
                _byDma[dmaCode] = market;
            }
            // Duplicate ZIPs: keep the first entry instead of letting a later row win.
            if (!_byZip.ContainsKey(zip))
            {
                _byZip[zip] = market;
            }
        }

        public void NameDma(int dmaCode, string name)
        {
            if (!_byDma.ContainsKey(dmaCode))
            {
                _byDma[dmaCode] = new DmaMarket(dmaCode, name);
            }
        }

        public DmaMarket FindByZip(string zip)
        {
            zip = NormalizeZip(zip);
            DmaMarket m;
            return zip != null && _byZip.TryGetValue(zip, out m) ? m : null;
        }

        public DmaMarket FindByDma(int dmaCode)
        {
            DmaMarket m;
            return _byDma.TryGetValue(dmaCode, out m) ? m : null;
        }

        public static string NormalizeZip(string zip)
        {
            if (string.IsNullOrWhiteSpace(zip))
            {
                return null;
            }
            var s = zip.Trim();
            int dash = s.IndexOf('-');
            if (dash > 0)
            {
                s = s.Substring(0, dash);
            }
            // Short or malformed ZIPs are rejected instead of being zero-padded into a different ZIP.
            if (s.Length != 5)
            {
                return null;
            }
            foreach (var ch in s)
            {
                if (!char.IsDigit(ch))
                {
                    return null;
                }
            }
            return s.PadLeft(5, '0');
        }

        /// <summary>Loads TSV/CSV text. Returns the number of rows added. Bad rows are skipped.</summary>
        public int LoadText(string text)
        {
            return LoadText(text, false);
        }

        /// <summary>
        /// Loads TSV/CSV text. When <paramref name="replaceExisting"/> is true, a later row replaces
        /// an existing ZIP so an admin <c>ZipDmaTablePath</c> file can override the bundled map.
        /// </summary>
        public int LoadText(string text, bool replaceExisting)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            int added = 0;
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }
                    var cols = line.Split(line.IndexOf('	') >= 0 ? '	' : ',');
                    if (cols.Length < 3)
                    {
                        continue;
                    }
                    var zip = cols[0].Trim().Trim('"');
                    int dma;
                    if (!int.TryParse(cols[1].Trim().Trim('"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out dma))
                    {
                        continue; // header or bad row
                    }
                    var name = cols[2].Trim().Trim('"');
                    if (NormalizeZip(zip) == null)
                    {
                        continue;
                    }
                    if (replaceExisting)
                    {
                        Replace(zip, dma, name);
                    }
                    else
                    {
                        Add(zip, dma, name);
                    }
                    added++;
                }
            }
            return added;
        }

        public int LoadFile(string path)
        {
            return LoadFile(path, false);
        }

        public int LoadFile(string path, bool replaceExisting)
        {
            return LoadText(File.ReadAllText(path), replaceExisting);
        }

        private void Replace(string zip, int dmaCode, string dmaName)
        {
            zip = NormalizeZip(zip);
            if (zip == null)
            {
                return;
            }
            DmaMarket market;
            if (!_byDma.TryGetValue(dmaCode, out market))
            {
                market = new DmaMarket(dmaCode, dmaName);
                _byDma[dmaCode] = market;
            }
            _byZip[zip] = market;
        }
    }
}
