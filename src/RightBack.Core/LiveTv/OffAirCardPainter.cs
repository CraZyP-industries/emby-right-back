using System;
using System.IO;

namespace RightBack.Core.LiveTv
{
    /// <summary>Draws the redesigned stand-by cards. Color bars and the present-day card stay on the earlier path.</summary>
    internal static class OffAirCardPainter
    {
        public static bool IsPaintedLook(string look)
        {
            return look == OffAirLookCatalog.TestCard
                || look == OffAirLookCatalog.StandBySlide
                || look == OffAirLookCatalog.CharacterGenerator
                || look == OffAirLookCatalog.DigitalCable
                || look == OffAirLookCatalog.ListingsBlue
                || look == OffAirLookCatalog.CableNavy
                || look == OffAirLookCatalog.SatelliteSlate
                || look == OffAirLookCatalog.RecorderIndigo;
        }

        public static bool TryWrite(string path, VirtualChannelDefinition channel, int width, int height, string look)
        {
            if (string.IsNullOrWhiteSpace(path) || width < 160 || height < 120)
            {
                return false;
            }
            try
            {
                var rgba = new byte[width * height * 4];
                string number = channel != null && !string.IsNullOrWhiteSpace(channel.Number) ? channel.Number.Trim() : "";
                string name = channel != null && !string.IsNullOrWhiteSpace(channel.Name) ? channel.Name.Trim() : "Channel";
                if (look == OffAirLookCatalog.TestCard) PaintTestCard(rgba, width, height, number, name);
                else if (look == OffAirLookCatalog.StandBySlide) PaintSlide(rgba, width, height, number, name);
                else if (look == OffAirLookCatalog.CharacterGenerator) PaintGenerator(rgba, width, height, number, name);
                else if (look == OffAirLookCatalog.DigitalCable) PaintDigital(rgba, width, height, number, name);
                else if (look == OffAirLookCatalog.ListingsBlue) PaintListings(rgba, width, height, number, name);
                else if (look == OffAirLookCatalog.CableNavy) PaintCable(rgba, width, height, number, name);
                else if (look == OffAirLookCatalog.SatelliteSlate) PaintSatellite(rgba, width, height, number, name);
                else if (look == OffAirLookCatalog.RecorderIndigo) PaintRecorder(rgba, width, height, number, name);
                else PaintFallback(rgba, width, height, number, name);
                File.WriteAllBytes(path, PngCodec.EncodeRgba(width, height, rgba));
                return new FileInfo(path).Length > 0;
            }
            catch (Exception)
            {
                try
                {
                    var rgba = new byte[width * height * 4];
                    string number = channel != null && !string.IsNullOrWhiteSpace(channel.Number) ? channel.Number.Trim() : "";
                    string name = channel != null && !string.IsNullOrWhiteSpace(channel.Name) ? channel.Name.Trim() : "Channel";
                    PaintFallback(rgba, width, height, number, name);
                    File.WriteAllBytes(path, PngCodec.EncodeRgba(width, height, rgba));
                    return new FileInfo(path).Length > 0;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        private static void PaintTestCard(byte[] px, int w, int h, string number, string name)
        {
            Fill(px, w, h, 0xC4C4C4);
            int safeX = SafeX(w);
            int safeY = SafeY(h);
            int cx = w / 2;
            int step = Math.Max(12, h / 14);
            for (int x = safeX; x <= w - safeX; x += step) VLine(px, w, h, x, safeY, h - safeY, 0x9C9C9C);
            for (int y = safeY; y <= h - safeY; y += step) HLine(px, w, h, y, safeX, w - safeX, 0x9C9C9C);

            int stepH = Math.Max(12, h / 18);
            int stepY = h - safeY - stepH;
            int bandH = Math.Max(72, (stepY - safeY) * 38 / 100);
            int bandTop = stepY - Math.Max(8, h / 32) - bandH;
            int radius = Math.Min((bandTop - safeY) * 42 / 100, w * 16 / 100);
            int circleCy = safeY + radius + Math.Max(6, h / 36);
            Disc(px, w, h, cx, circleCy, radius, 0xD8D8D8);
            Ring(px, w, h, cx, circleCy, radius, Math.Max(3, h / 80), 0x1A1A1A);
            Ring(px, w, h, cx, circleCy, radius * 62 / 100, Math.Max(2, h / 120), 0x1A1A1A);
            Ring(px, w, h, cx, circleCy, radius * 28 / 100, Math.Max(2, h / 140), 0x1A1A1A);

            int arm = radius * 88 / 100;
            int thick = Math.Max(2, h / 180);
            FillRect(px, w, h, cx - thick / 2, circleCy - arm, thick, arm * 2, 0x111111);
            FillRect(px, w, h, cx - arm, circleCy - thick / 2, arm * 2, thick, 0x111111);

            int corner = Math.Max(12, Math.Min(h / 16, radius * 48 / 100));
            int insetX = safeX + corner;
            int insetY = safeY + corner;
            Disc(px, w, h, insetX, insetY, corner, 0x1A1A1A);
            Disc(px, w, h, w - insetX, insetY, corner, 0xF4F4F4);
            Ring(px, w, h, w - insetX, insetY, corner, Math.Max(2, h / 140), 0x1A1A1A);
            int lowerCornerY = Math.Min(bandTop - corner - 4, circleCy + radius + corner);
            Disc(px, w, h, insetX, lowerCornerY, corner, 0x6E6E6E);
            Ring(px, w, h, insetX, lowerCornerY, corner, Math.Max(2, h / 160), 0x1A1A1A);
            Disc(px, w, h, w - insetX, lowerCornerY, corner, 0x3A3A3A);

            int wedgeLeft = safeX + corner * 2 + 8;
            int wedgeRight = cx - radius - 8;
            int wedgeRoom = Math.Max(12, wedgeRight - wedgeLeft);
            int wedgeBar = Math.Max(2, Math.Min(w / 70, wedgeRoom / 16));
            int wedgeH = Math.Max(20, radius * 80 / 100);
            DrawWedge(px, w, h, wedgeLeft, circleCy, wedgeBar, wedgeH, 1);
            DrawWedge(px, w, h, w - wedgeLeft, circleCy, wedgeBar, wedgeH, -1);

            int steps = 8;
            int stepW = (w - safeX * 2) / steps;
            int stripW = stepW * steps;
            int outline = Math.Max(2, h / 180);
            FillRect(px, w, h, safeX - outline, stepY - outline, stripW + outline * 2, stepH + outline * 2, 0x1A1A1A);
            for (int i = 0; i < steps; i++)
            {
                // Skip the card gray so no step disappears into the background.
                int v = 16 + i * 32;
                uint shade = (uint)((v << 16) | (v << 8) | v);
                FillRect(px, w, h, safeX + i * stepW + 1, stepY, stepW - 2, stepH, shade);
            }

            FillRect(px, w, h, safeX, bandTop, w - safeX * 2, bandH, 0x1A1A1A);
            string station = string.IsNullOrEmpty(number) ? name : number + "  " + name;
            int bandPad = Math.Max(12, h / 36);
            int gap = Math.Max(6, h / 60);
            int innerH = bandH - bandPad * 2;
            int mainBox = (innerH - gap) * 48 / 100;
            OffAirLettering.DrawInBox(px, w, h, "PLEASE STAND BY", safeX + 8, bandTop + bandPad, w - safeX * 2 - 16, mainBox, Math.Max(4, h / 12), Math.Max(2, h / 36), OffAirLettering.Face.Period, 0xF2F2F2, 0x000000, 0);
            OffAirLettering.DrawInBox(px, w, h, station, safeX + 8, bandTop + bandPad + mainBox + gap, w - safeX * 2 - 16, innerH - mainBox - gap, Math.Max(4, h / 12), Math.Max(2, h / 36), OffAirLettering.Face.Period, 0xF2F2F2, 0x000000, 0);
        }

        private static void DrawWedge(byte[] px, int w, int h, int edgeX, int cy, int maxBar, int wedgeH, int dir)
        {
            int y = cy - wedgeH / 2;
            int x = edgeX;
            for (int group = 0; group < 4; group++)
            {
                int bar = Math.Max(1, maxBar - group * Math.Max(1, maxBar / 5));
                int gap = Math.Max(1, bar / 2);
                for (int i = 0; i < 3; i++)
                {
                    int left = dir > 0 ? x : x - bar;
                    uint shade = i % 2 == 0 ? 0x111111u : 0xF2F2F2u;
                    FillRect(px, w, h, left, y, bar, wedgeH, shade);
                    x += dir * (bar + gap);
                }
                x += dir * gap;
            }
        }

        private static void PaintSlide(byte[] px, int w, int h, string number, string name)
        {
            Fill(px, w, h, 0xC65A12);
            int cx = w / 2;
            int cy = h * 46 / 100;
            uint[] rings = { 0x6E2C10, 0xE09A1C, 0xF4E2B8, 0x8C3C14, 0xF0C24A, 0x6E2C10, 0xE8B03A };
            int maxR = Math.Min(w, h) * 58 / 100;
            for (int i = 0; i < rings.Length; i++)
            {
                int r = maxR - i * (maxR / rings.Length);
                Disc(px, w, h, cx, cy, r, rings[i]);
            }
            int stripeH = Math.Max(7, h / 32);
            uint[] stripe = { 0xF4E2B8, 0xF0C24A, 0xE07A1F, 0x8C3C14 };
            int stripeTop = h - SafeY(h) - stripe.Length * stripeH;
            for (int i = 0; i < stripe.Length; i++)
            {
                FillRect(px, w, h, 0, stripeTop + i * stripeH, w, stripeH, stripe[i]);
            }

            int safeX = SafeX(w);
            int outline = Math.Max(4, h / 80);
            int panelW = w - safeX * 2;
            int panelH = Math.Max(110, h * 52 / 100);
            int panelY = Math.Max(SafeY(h), cy - panelH / 2);
            if (panelY + panelH > stripeTop - outline)
            {
                panelY = Math.Max(SafeY(h), stripeTop - outline - panelH);
            }
            Rounded(px, w, h, safeX, panelY, panelW, panelH, 0x6E2C10);
            Rounded(px, w, h, safeX + outline, panelY + outline, panelW - outline * 2, panelH - outline * 2, 0xF4E2B8);

            string station = Join(number, name);
            int innerX = safeX + outline + 8;
            int innerW = panelW - outline * 2 - 16;
            int half = (panelH - outline * 2) / 2;
            OffAirLettering.DrawInBox(px, w, h, "PLEASE STAND BY", innerX, panelY + outline, innerW, half, Math.Max(5, h / 9), Math.Max(3, h / 18), OffAirLettering.Face.Seventies, 0x6E2C10, 0xE09A1C, 0);
            OffAirLettering.DrawInBox(px, w, h, station, innerX, panelY + outline + half, innerW, half - 4, Math.Max(4, h / 10), Math.Max(3, h / 20), OffAirLettering.Face.Seventies, 0x6E2C10, 0xE09A1C, 0);
        }

        private static void PaintGenerator(byte[] px, int w, int h, string number, string name)
        {
            Fill(px, w, h, 0x0000A8);
            int safeX = SafeX(w);
            int safeY = SafeY(h);
            int rows = 6;
            int rowH = (h - safeY * 2) / rows;
            for (int i = 0; i < rows; i++)
            {
                uint fill = (i % 2 == 0) ? 0x000078u : 0x0000A0u;
                FillRect(px, w, h, safeX, safeY + i * rowH, w - safeX * 2, rowH - Math.Max(2, h / 160), fill);
                FillRect(px, w, h, safeX, safeY + i * rowH + rowH - Math.Max(2, h / 160), w - safeX * 2, Math.Max(2, h / 160), 0x3A3AD0);
            }
            int shadow = Math.Max(2, h / 180);
            int rule = Math.Max(2, h / 160);
            int padX = Math.Max(12, w / 40);
            int padY = Math.Max(6, rowH / 6);
            int textW = w - safeX * 2 - padX * 2;
            int textH = rowH - rule - padY * 2;
            OffAirLettering.DrawInBox(px, w, h, "PLEASE STAND BY", safeX + padX, safeY + padY, textW, textH, Math.Max(4, h / 12), Math.Max(2, h / 28), OffAirLettering.Face.Pixel, 0xFFFF55, 0x000000, shadow);
            OffAirLettering.DrawInBox(px, w, h, string.IsNullOrEmpty(number) ? "--" : number, safeX + padX, safeY + rowH * 2 + padY, textW, textH, Math.Max(4, h / 10), Math.Max(2, h / 24), OffAirLettering.Face.Pixel, 0xFFFFFF, 0x000000, shadow);
            OffAirLettering.DrawInBox(px, w, h, name, safeX + padX, safeY + rowH * 3 + padY, textW, textH, Math.Max(4, h / 11), Math.Max(2, h / 26), OffAirLettering.Face.Pixel, 0xFFFF55, 0x000000, shadow);
            OffAirLettering.DrawInBox(px, w, h, "OFF AIR", safeX + padX, safeY + rowH * 5 + padY, textW, textH, Math.Max(3, h / 14), Math.Max(2, h / 32), OffAirLettering.Face.Pixel, 0xFFFFFF, 0x000000, shadow);
        }

        private static void PaintDigital(byte[] px, int w, int h, string number, string name)
        {
            for (int y = 0; y < h; y++)
            {
                int t = y * 255 / Math.Max(1, h - 1);
                uint color = Lerp(0x04101C, 0x1C5E8C, t);
                HLine(px, w, h, y, 0, w, color);
            }
            // Gloss band across the top.
            for (int y = 0; y < h / 5; y++)
            {
                int fade = 180 - y * 180 / Math.Max(1, h / 5);
                uint gloss = Lerp(0x04101C, 0xD7F4FF, Math.Max(0, fade));
                HLine(px, w, h, y, 0, w, Lerp(Lerp(0x04101C, 0x1C5E8C, y * 255 / Math.Max(1, h - 1)), gloss, 90));
            }
            // Diagonal light sweep.
            int sweep = Math.Max(16, w / 22);
            int sweepEnd = h * 28 / 100;
            for (int y = 0; y < sweepEnd; y++)
            {
                int x = w / 8 + y * w / Math.Max(1, h);
                FillRect(px, w, h, x, y, sweep, 1, 0xE7F7FF);
                FillRect(px, w, h, x + sweep, y, Math.Max(4, sweep / 3), 1, 0x8FCBEA);
            }
            int lensR = Math.Max(16, h / 11);
            int lensX = w * 84 / 100;
            int lensY = h * 16 / 100;
            Disc(px, w, h, lensX, lensY, lensR, 0x2A6A98);
            Ring(px, w, h, lensX, lensY, lensR, Math.Max(3, h / 80), 0xF2FBFF);
            Disc(px, w, h, lensX + lensR * 55 / 100, lensY + lensR * 45 / 100, Math.Max(8, h / 22), 0xB7E4F8);
            Disc(px, w, h, lensX - lensR * 70 / 100, lensY - lensR * 35 / 100, Math.Max(5, h / 32), 0xF7FDFF);

            int safeX = SafeX(w);
            int safeY = SafeY(h);
            OffAirLettering.DrawInBox(px, w, h, "PLEASE STAND BY", safeX, h * 32 / 100, w - safeX * 2, h * 26 / 100, Math.Max(5, h / 9), Math.Max(3, h / 20), OffAirLettering.Face.CondensedItalic, 0xFFFFFF, 0x021018, Math.Max(2, h / 140));

            int barH = Math.Max(56, h * 20 / 100);
            int barY = h - safeY - barH;
            FillRect(px, w, h, safeX, barY, w - safeX * 2, barH, 0x082033);
            FillRect(px, w, h, safeX, barY, w - safeX * 2, Math.Max(3, h / 90), 0x9BE0FF);
            FillRect(px, w, h, safeX, barY, Math.Max(8, w / 70), barH, 0x7ED0F5);
            string station = Join(number, name);
            int barPad = Math.Max(6, h / 40);
            OffAirLettering.DrawInBox(px, w, h, station, safeX + 16, barY + barPad, w - safeX * 2 - 28, barH - barPad * 2, Math.Max(4, h / 12), Math.Max(3, h / 28), OffAirLettering.Face.CondensedItalic, 0xFFFFFF, 0x021018, 0);
        }

        private static void PaintListings(byte[] px, int w, int h, string number, string name)
        {
            Fill(px, w, h, 0x0A1A7A);
            int safeX = SafeX(w);
            int safeY = SafeY(h);
            int gridX = safeX;
            int gridY = safeY;
            int gridW = w - safeX * 2;
            int gridH = h - safeY * 2;
            int headerH = Math.Max(44, gridH / 5);
            int rowH = (gridH - headerH) / 3;
            int chW = Math.Max(80, gridW / 4);
            DrawCell(px, w, h, gridX, gridY, gridW, headerH, 0x071257);
            DrawCell(px, w, h, gridX, gridY + headerH, chW, rowH * 3, 0x071257);
            DrawCell(px, w, h, gridX + chW, gridY + headerH, gridW - chW, rowH, 0x0C2288);
            DrawCell(px, w, h, gridX + chW, gridY + headerH + rowH, gridW - chW, rowH, 0x0A1A7A);
            DrawCell(px, w, h, gridX + chW, gridY + headerH + rowH * 2, gridW - chW, rowH, 0x071257);
            int shadow = Math.Max(2, h / 160);
            int border = 3;
            int pad = Math.Max(10, h / 28);
            int inset = border + pad;
            OffAirLettering.DrawInBox(px, w, h, "PLEASE STAND BY", gridX + inset, gridY + inset, gridW - inset * 2, headerH - inset * 2, Math.Max(3, h / 12), Math.Max(2, h / 28), OffAirLettering.Face.Pixel, 0xFFE347, 0x000000, shadow);
            OffAirLettering.DrawInBox(px, w, h, string.IsNullOrEmpty(number) ? "--" : number, gridX + inset, gridY + headerH + inset, chW - inset * 2, rowH * 3 - inset * 2, Math.Max(4, h / 8), Math.Max(2, h / 22), OffAirLettering.Face.Pixel, 0xFFE347, 0x000000, shadow);
            OffAirLettering.DrawInBox(px, w, h, name, gridX + chW + inset, gridY + headerH + inset, gridW - chW - inset * 2, rowH - inset * 2, Math.Max(3, h / 11), Math.Max(2, h / 26), OffAirLettering.Face.Pixel, 0xFFE347, 0x000000, shadow);
            OffAirLettering.DrawInBox(px, w, h, "OFF AIR", gridX + chW + inset, gridY + headerH + rowH * 2 + inset, gridW - chW - inset * 2, rowH - inset * 2, Math.Max(3, h / 14), Math.Max(2, h / 32), OffAirLettering.Face.Pixel, 0xFFE347, 0x000000, shadow);
        }

        private static void PaintCable(byte[] px, int w, int h, string number, string name)
        {
            Fill(px, w, h, 0x071433);
            int safeX = SafeX(w);
            int safeY = SafeY(h);
            int bannerY = safeY + (h - safeY * 2) * 16 / 100;
            int bannerH = (h - safeY * 2) * 68 / 100;
            int bevel = Math.Max(8, h / 42);
            Bevel(px, w, h, safeX, bannerY, w - safeX * 2, bannerH, 0x12307A, 0x6E96E0, 0x040C22, bevel);
            int goldH = Math.Max(14, h / 16);
            FillRect(px, w, h, safeX + bevel, bannerY + bevel, w - safeX * 2 - bevel * 2, goldH, 0xF2B01E);
            FillRect(px, w, h, safeX + bevel, bannerY + bevel, w - safeX * 2 - bevel * 2, Math.Max(2, goldH / 4), 0xFFE08A);
            FillRect(px, w, h, safeX + bevel, bannerY + bevel + goldH - Math.Max(2, goldH / 5), w - safeX * 2 - bevel * 2, Math.Max(2, goldH / 5), 0xA87410);

            int box = Math.Min(bannerH - goldH - bevel * 3, Math.Max(64, h * 32 / 100));
            int boxX = safeX + bevel + Math.Max(8, w / 50);
            int boxY = bannerY + bevel + goldH + (bannerH - bevel * 2 - goldH - box) / 2;
            Bevel(px, w, h, boxX, boxY, box, box, 0x08183C, 0xF2B01E, 0x040C22, Math.Max(4, h / 80));
            string num = string.IsNullOrEmpty(number) ? "--" : number;
            int numPad = Math.Max(14, box / 5);
            OffAirLettering.DrawInBox(px, w, h, num, boxX + numPad, boxY + numPad, box - numPad * 2, box - numPad * 2, Math.Max(4, box / 5), Math.Max(2, box / 12), OffAirLettering.Face.Banner, 0xF2B01E, 0x000000, 0);

            int textX = boxX + box + Math.Max(10, w / 60);
            int textW = safeX + (w - safeX * 2) - bevel - textX - 8;
            int textTop = bannerY + bevel + goldH + 4;
            int textH = bannerH - bevel * 2 - goldH - 8;
            OffAirLettering.DrawInBox(px, w, h, "PLEASE STAND BY", textX, textTop, textW, textH * 62 / 100, Math.Max(4, h / 7), Math.Max(2, h / 14), OffAirLettering.Face.Banner, 0xFFFFFF, 0x06102E, 0);
            OffAirLettering.DrawInBox(px, w, h, name, textX, textTop + textH * 64 / 100, textW, textH * 34 / 100, Math.Max(3, h / 14), Math.Max(2, h / 28), OffAirLettering.Face.Banner, 0xFFFFFF, 0x06102E, 0);
        }

        private static void PaintSatellite(byte[] px, int w, int h, string number, string name)
        {
            Fill(px, w, h, 0x152238);
            int safeX = SafeX(w);
            int safeY = SafeY(h);
            int gap = Math.Max(8, w / 70);
            int tileW = Math.Max(110, w * 30 / 100);
            int tileH = h - safeY * 2;
            FillRect(px, w, h, safeX, safeY, tileW, tileH, 0xFFD21F);
            FillRect(px, w, h, safeX, safeY, tileW, Math.Max(4, h / 70), 0xFFE98A);
            FillRect(px, w, h, safeX, safeY + tileH - Math.Max(4, h / 70), tileW, Math.Max(4, h / 70), 0xC9A010);
            int panelX = safeX + tileW + gap;
            int panelW = w - safeX - panelX;
            FillRect(px, w, h, panelX, safeY, panelW, tileH, 0x2B4070);
            FillRect(px, w, h, panelX, safeY, panelW, Math.Max(4, h / 80), 0x4A6498);

            string num = string.IsNullOrEmpty(number) ? "--" : number;
            int tilePadX = Math.Max(16, tileW / 7);
            int tilePadY = Math.Max(16, tileH / 10);
            int panelPad = Math.Max(18, panelW / 10);
            OffAirLettering.DrawInBox(px, w, h, num, safeX + tilePadX, safeY + tilePadY, tileW - tilePadX * 2, tileH - tilePadY * 2, Math.Max(6, h / 5), Math.Max(3, h / 14), OffAirLettering.Face.Banner, 0x152238, 0x000000, 0);
            OffAirLettering.DrawInBox(px, w, h, "PLEASE STAND BY", panelX + panelPad, safeY + panelPad, panelW - panelPad * 2, tileH * 54 / 100, Math.Max(4, h / 8), Math.Max(2, h / 18), OffAirLettering.Face.Banner, 0xFFFFFF, 0x101828, 0);
            OffAirLettering.DrawInBox(px, w, h, name, panelX + panelPad, safeY + tileH * 56 / 100, panelW - panelPad * 2, tileH * 40 / 100 - panelPad, Math.Max(3, h / 12), Math.Max(2, h / 28), OffAirLettering.Face.Banner, 0xFFD21F, 0x101828, 0);
        }

        private static void PaintRecorder(byte[] px, int w, int h, string number, string name)
        {
            Fill(px, w, h, 0x1B1445);
            int safeX = SafeX(w);
            int safeY = SafeY(h);
            int cardW = w - safeX * 2;
            int gap = Math.Max(8, h / 32);
            int cardH = (h - safeY * 2 - gap * 2) / 3;
            string[] lines = { "PLEASE STAND BY", string.IsNullOrEmpty(number) ? "--" : number, name };
            uint[] colors = { 0xF2EEFF, 0xF7C948, 0xF2EEFF };
            for (int i = 0; i < 3; i++)
            {
                int y = safeY + i * (cardH + gap);
                if (i == 1)
                {
                    int t = Math.Max(4, h / 70);
                    Rounded(px, w, h, safeX, y, cardW, cardH, 0xF7C948);
                    Rounded(px, w, h, safeX + t, y + t, cardW - t * 2, cardH - t * 2, 0x2A2166);
                    int padX = Math.Max(18, cardW / 14);
                    int padY = Math.Max(10, cardH / 5);
                    OffAirLettering.DrawInBox(px, w, h, lines[i], safeX + t + padX, y + t + padY, cardW - t * 2 - padX * 2, cardH - t * 2 - padY * 2, Math.Max(4, cardH / 3), Math.Max(2, cardH / 8), OffAirLettering.Face.Rounded, colors[i], 0x120C30, 0);
                }
                else
                {
                    Rounded(px, w, h, safeX, y, cardW, cardH, 0x2A2166);
                    int padX = Math.Max(18, cardW / 14);
                    int padY = Math.Max(10, cardH / 5);
                    OffAirLettering.DrawInBox(px, w, h, lines[i], safeX + padX, y + padY, cardW - padX * 2, cardH - padY * 2, Math.Max(4, cardH / 3), Math.Max(2, cardH / 8), OffAirLettering.Face.Rounded, colors[i], 0x120C30, 0);
                }
            }
        }

        private static void PaintFallback(byte[] px, int w, int h, string number, string name)
        {
            Fill(px, w, h, 0x101820);
            int safeX = SafeX(w);
            int safeY = SafeY(h);
            int gap = Math.Max(10, h / 28);
            int band = ((h - safeY * 2) - gap * 2) / 3;
            int textW = w - safeX * 2;
            OffAirLettering.DrawInBox(px, w, h, "PLEASE STAND BY", safeX, safeY, textW, band, Math.Max(4, h / 14), 2, OffAirLettering.Face.Banner, 0xFFFFFF, 0x000000, 0);
            OffAirLettering.DrawInBox(px, w, h, string.IsNullOrEmpty(number) ? "--" : number, safeX, safeY + band + gap, textW, band, Math.Max(4, h / 12), 2, OffAirLettering.Face.Banner, 0xFFE08A, 0x000000, 0);
            OffAirLettering.DrawInBox(px, w, h, name, safeX, safeY + 2 * (band + gap), textW, band, Math.Max(3, h / 16), 2, OffAirLettering.Face.Banner, 0xFFFFFF, 0x000000, 0);
        }

        private static string Join(string number, string name)
        {
            return string.IsNullOrEmpty(number) ? name : number + "  " + name;
        }

        private static int SafeX(int w) { return Math.Max(16, w / 10); }
        private static int SafeY(int h) { return Math.Max(12, h / 10); }

        private static void DrawCell(byte[] px, int w, int h, int x, int y, int cw, int ch, uint fill)
        {
            FillRect(px, w, h, x, y, cw, ch, fill);
            int t = 3;
            FillRect(px, w, h, x, y, cw, t, 0x8EA0EA);
            FillRect(px, w, h, x, y + ch - t, cw, t, 0x8EA0EA);
            FillRect(px, w, h, x, y, t, ch, 0x8EA0EA);
            FillRect(px, w, h, x + cw - t, y, t, ch, 0x8EA0EA);
        }

        private static void Bevel(byte[] px, int w, int h, int x, int y, int bw, int bh, uint fill, uint light, uint dark, int t)
        {
            FillRect(px, w, h, x, y, bw, bh, fill);
            FillRect(px, w, h, x, y, bw, t, light);
            FillRect(px, w, h, x, y, t, bh, light);
            FillRect(px, w, h, x, y + bh - t, bw, t, dark);
            FillRect(px, w, h, x + bw - t, y, t, bh, dark);
        }

        private static void Rounded(byte[] px, int w, int h, int x, int y, int cw, int ch, uint fill)
        {
            if (cw < 2 || ch < 2)
            {
                return;
            }
            int r = Math.Max(8, Math.Min(cw, ch) / 5);
            r = Math.Min(r, Math.Min(cw, ch) / 2);
            int r2 = r * r;
            int x2 = x + cw;
            int y2 = y + ch;
            for (int py = y; py < y2; py++)
            {
                for (int px0 = x; px0 < x2; px0++)
                {
                    int dx = 0;
                    int dy = 0;
                    if (px0 < x + r) dx = x + r - px0;
                    else if (px0 >= x2 - r) dx = px0 - (x2 - r - 1);
                    if (py < y + r) dy = y + r - py;
                    else if (py >= y2 - r) dy = py - (y2 - r - 1);
                    if (dx > 0 && dy > 0 && dx * dx + dy * dy > r2)
                    {
                        continue;
                    }
                    Set(px, w, h, px0, py, fill);
                }
            }
        }

        private static void Fill(byte[] px, int w, int h, uint color)
        {
            FillRect(px, w, h, 0, 0, w, h, color);
        }

        private static void FillRect(byte[] px, int w, int h, int x, int y, int rw, int rh, uint color)
        {
            int x2 = Math.Min(w, x + rw);
            int y2 = Math.Min(h, y + rh);
            for (int py = Math.Max(0, y); py < y2; py++)
            {
                for (int px0 = Math.Max(0, x); px0 < x2; px0++)
                {
                    Set(px, w, h, px0, py, color);
                }
            }
        }

        private static void HLine(byte[] px, int w, int h, int y, int x1, int x2, uint color)
        {
            if (y < 0 || y >= h) return;
            for (int x = Math.Max(0, x1); x < Math.Min(w, x2); x++) Set(px, w, h, x, y, color);
        }

        private static void VLine(byte[] px, int w, int h, int x, int y1, int y2, uint color)
        {
            if (x < 0 || x >= w) return;
            for (int y = Math.Max(0, y1); y < Math.Min(h, y2); y++) Set(px, w, h, x, y, color);
        }

        private static void Disc(byte[] px, int w, int h, int cx, int cy, int r, uint color)
        {
            int r2 = r * r;
            for (int y = cy - r; y <= cy + r; y++)
            {
                for (int x = cx - r; x <= cx + r; x++)
                {
                    int dx = x - cx;
                    int dy = y - cy;
                    if (dx * dx + dy * dy <= r2) Set(px, w, h, x, y, color);
                }
            }
        }

        private static void Ring(byte[] px, int w, int h, int cx, int cy, int r, int thickness, uint color)
        {
            int outer = r * r;
            int innerR = Math.Max(0, r - thickness);
            int inner = innerR * innerR;
            for (int y = cy - r; y <= cy + r; y++)
            {
                for (int x = cx - r; x <= cx + r; x++)
                {
                    int dx = x - cx;
                    int dy = y - cy;
                    int d = dx * dx + dy * dy;
                    if (d <= outer && d >= inner) Set(px, w, h, x, y, color);
                }
            }
        }

        private static uint Lerp(uint a, uint b, int t)
        {
            int ar = (int)((a >> 16) & 0xFF), ag = (int)((a >> 8) & 0xFF), ab = (int)(a & 0xFF);
            int br = (int)((b >> 16) & 0xFF), bg = (int)((b >> 8) & 0xFF), bb = (int)(b & 0xFF);
            int r = ar + (br - ar) * t / 255;
            int g = ag + (bg - ag) * t / 255;
            int bl = ab + (bb - ab) * t / 255;
            return (uint)((r << 16) | (g << 8) | bl);
        }

        private static void Set(byte[] px, int w, int h, int x, int y, uint color)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int i = (y * w + x) * 4;
            px[i] = (byte)((color >> 16) & 0xFF);
            px[i + 1] = (byte)((color >> 8) & 0xFF);
            px[i + 2] = (byte)(color & 0xFF);
            px[i + 3] = 255;
        }
    }
}
