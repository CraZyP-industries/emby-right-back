using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// Show-specific promos: filler clips that promote one TV show or movie. Such a clip is kept out of ordinary
    /// breaks and is only played in the gap right before a matching program.
    ///
    /// A clip is tagged either by an Emby tag "promo-for:&lt;title&gt;" (also "promo-for=&lt;title&gt;" or "promo for &lt;title&gt;"),
    /// which wins, or by the built-in list below, keyed by the clip path relative to the filler library root.
    /// The built-in list comes from the December 2026 review of the Filler library.
    /// </summary>
    public static class ShowPromoCatalog
    {
        public const string TagPrefix = "promo-for";

        private static readonly Dictionary<string, string> BuiltIn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "bumps/classic_tv/imwithherpromos__I_m With Her promos 1.mp4", "I'm with Her" },
            { "bumps/classic_tv/imwithherpromos__I_m with Her promos 2.mp4", "I'm with Her" },
            { "bumps/mystery_suspense/8HQ6-j-TOEs - Bloodlines ： Murder In The Family (1993) Promo - NBC - WAFF 48 - Huntsville, Ala.mp4", "Bloodlines: Murder in the Family" },
            { "bumps/mystery_suspense/HitchcockTrailers__1935The39Steps.mp4", "The 39 Steps" },
            { "bumps/mystery_suspense/HitchcockTrailers__1935The39Steps_512kb.mp4", "The 39 Steps" },
            { "bumps/mystery_suspense/HitchcockTrailers__1940ForeignCorrespondent.mp4", "Foreign Correspondent" },
            { "bumps/mystery_suspense/HitchcockTrailers__1940ForeignCorrespondent_512kb.mp4", "Foreign Correspondent" },
            { "bumps/mystery_suspense/HitchcockTrailers__1940Rebecca.mp4", "Rebecca" },
            { "bumps/mystery_suspense/HitchcockTrailers__1940Rebecca_512kb.mp4", "Rebecca" },
            { "bumps/mystery_suspense/HitchcockTrailers__1942Saboteur.mp4", "Saboteur" },
            { "bumps/mystery_suspense/HitchcockTrailers__1942Saboteur_512kb.mp4", "Saboteur" },
            { "bumps/mystery_suspense/HitchcockTrailers__1943ShadowOfADoubt.mp4", "Shadow of a Doubt" },
            { "bumps/mystery_suspense/TLG3kKNbrus - WGN Channel 9 - Fright Night (Promo, 1986).mp4", "Fright Night" },
            { "bumps/mystery_suspense/the-new-alfred-hitchcock-presents-complete__Extras_The New Alfred Hitchcock Presents Sci-Fi Channel Promo.mp4", "The New Alfred Hitchcock Presents" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E11 And When The Sky Was Opened).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E12 What You Need).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E13 The Four Of Us Are Dying).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E14 Third From The Sun).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E15 I Shot An Arrow Into The Air).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E16 The Hitch-Hiker).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E17 The Fever).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E18 The Last Flight).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E19 The Purple Testament).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s1_1959-60__Twilight Zone promo (S1E20 Elegy).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E13 Back There).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E14 The Whole Truth).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E15 The Invaders).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E16 A Penny For Your Thoughts).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E17 Twenty Two).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E18 The Odyssey Of Flight 33).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E19 Mr. Dingle, The Strong).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E20 Static).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E22 Long Distance Call).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s2_1960-61__Twilight Zone promo (S2E23 A Hundred Yards Over The Rim).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E02 Steel).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E03 Nightmare At 20,000 Feet).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E04 A Kind Of A Stopwatch).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E05 The Last Night Of A Jockey).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E06 Living Doll).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E07 The Old Man In The Cave).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E08 Uncle Simon).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E09 Probe 7, Over And Out).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E10 The 7th Is Made Up Of Phantoms).mp4", "The Twilight Zone" },
            { "bumps/mystery_suspense/tz_promos_s5_1963-64__Twilight Zone promo (S5E11 A Short Drink From A Certain Fountain).mp4", "The Twilight Zone" },
            { "bumps/ny_local/1995-promo-for-new-york-undercover__1995 promo for New York Undercover.mp4", "New York Undercover" },
            { "bumps/ny_local/1996-promo-for-new-york-undercover__1996 promo for New York Undercover.mp4", "New York Undercover" },
            { "bumps/ny_wabc/NJY-006_149632-150087__149632_Eye-of-the-Beholder-Movie-Promo-ABC-WABC-7_2000-01-25.ia.mp4", "Eye of the Beholder" },
            { "bumps/ny_wabc/NJY-006_270469-271073__270469_Two-Guys-and-a-Girl-Super-January-Wednesday-Promo-WABC-7_2000-01-25.mp4", "Two Guys and a Girl" },
            { "bumps/ny_wcbs/NJY-008_102653-102954__102653_Above-the-Law-Movie-Promo-CBS_1991-11-06.mp4", "Above the Law" },
            { "bumps/ny_wcbs/NJY-008_122395-123319__122395_For-The-Boys-Movie-Promo-CBS-WCBS-2_1991-11-06.ia.mp4", "For the Boys" },
            { "bumps/ny_wcbs/NJY-008_126709-127012__126709_The-Carol-Burnett-Show-Guest-Stars-Promo-CBS_1991-11-06.mp4", "The Carol Burnett Show" },
            { "bumps/ny_wcbs/NJY-008_172324-172949__172324_In-a-Childs-Name-Movie-Promo-Clip-CBS_WCBS-2_1991-11-13.ia.mp4", "In a Child's Name" },
            { "bumps/ny_wcbs/NJY-008_26026-26327__26026_Promo-for-Princesses-Sitcom-CBS_WCBS-2_1991-10-25.ia.mp4", "Princesses" },
            { "bumps/ny_wcbs/NJY-008_82731-83035__82731_Face-to-Face-with-Connie-Chung-Promotional-Clip-CBS-WCBS-2_1991-11-06.mp4", "Face to Face with Connie Chung" },
            { "bumps/ny_wnbc/NJY-001_114848-115746__114848_Ambush-in-Waco-Premiere-Promo-NBC-WNBC-4_1993-05-20.mp4", "Ambush in Waco" },
            { "bumps/ny_wnbc/NJY-001_140405-141305__140405_Sliver-Movie-Trailer-Promotional-Clip-NBC-WNBC-4_1993-05-20.mp4", "Sliver" },
            { "bumps/ny_wnbc/NJY-001_142207-142410__142207_Cheers-Show-Return-Promo-Clip-NBC-WNBC-4_1993-05-20.ia.mp4", "Cheers" },
            { "bumps/ny_wnbc/NJY-001_163265-164166__163265_Frasier-TV-Series-Premiere-Promo-NBC-WNBC-4_1993-05-20.mp4", "Frasier" },
            { "bumps/ny_wnbc/NJY-001_17347-17954__17347_Saved-by-the-Bell-Primetime-Special-Promo-Clip-NBC-WNBC-4_1993-05-20.mp4", "Saved by the Bell" },
            { "bumps/ny_wnbc/NJY-001_69787-70085__69787_The-Tonight-Show-Live-from-Cheers-Promo-NBC-WNBC-4_1993-05-20.ia.mp4", "The Tonight Show" },
            { "bumps/ny_wnbc/NJY-001_90549-90777__90549_Cheers-Series-Finale-Interstitial-Promo-NBC-WNBC-4_1993-05-20.ia.mp4", "Cheers" },
            { "bumps/ny_wnbc/NJY-001_90778-91451__90778_Mad-About-You-Sitcom-Promo-NBC-WNBC-4_1993-05-20.mp4", "Mad About You" },
            { "bumps/ny_wnbc/NJY-001_95199-95426__95199_Cheers-Finale-Celebration-Promo-Clip-NBC-WNBC-4_1993-05-20.ia.mp4", "Cheers" },
            { "bumps/ny_wnet/NJY-002_62144-63074__62144_The-Last-Waltz-Promo-PBS-WNET-13_1986-03-05.mp4", "The Last Waltz" },
            { "bumps/ny_wnet/NJY-010_123931-124729__123931_Nature-Conservation-Promo-Clip-PBS-WNET-13_1988-03-13.mp4", "Nature" },
            { "bumps/ny_wnew/NJY-033_16186-16325__16186_Solid-Gold-Promo-Interstitial-FOX-WNYW-5_1987-04-18.mp4", "Solid Gold" },
            { "bumps/ny_wnew/NJY-033_179839-180462__179839_Clip-Promo-King-of-Kings-TV-Spot-FOX-WNYW-5_1987-04-18.mp4", "King of Kings" },
            { "bumps/ny_wnew/NJY-033_268719-269021__268719_Clip-Promo-MASH-Time-Slot-Change-on-FOX-Channel-5_FOX_WNYW_1987-07-16.mp4", "M*A*S*H" },
            { "bumps/ny_wnew/NJY-033_376621-377233__376621_Clip-Promo-Beans-Baxter-Series-Premiere-on-FOX-WNYW-5_1987-07-16.ia.mp4", "The Beans Baxter Show" },
            { "bumps/ny_wnew/NJY-033_454477-455379__454477_Clip-Promo-Werewolf-Encore-Presentation-FOX-WNYW-5_1987-07-16.mp4", "Werewolf" },
            { "bumps/ny_wnew/NJY-033_458982-459585__458982_Promo-The-Deep-FOX-WNYW-5_1987-07-16.mp4", "The Deep" },
            { "bumps/ny_wnew/NJY-033_96414-97017__96414_Clip-Promo-21-Jump-Street-on-FOX-WNYW-5_1987-04-18.mp4", "21 Jump Street" },
            { "bumps/ny_wor/NJY-018_222851-223030__222851_Untouchables-Promo-Teaser-Monday-8pm-WWOR_1993-01-20.mp4", "The Untouchables" },
            { "bumps/ny_wor/NJY-018_263823-264735__263823_Clip-TV-Promo-Kung-Fu-Series-Premiere-Trailer_WWOR-9_1993-01-20.mp4", "Kung Fu: The Legend Continues" },
            { "bumps/ny_wor/NJY-018_328441-328896__328441_Promo-Kung-Fu-The-Legend-Continues-Series-Premiere-WWOR-9_1993-01-20.mp4", "Kung Fu: The Legend Continues" },
            { "bumps/ny_wpix/NJY-011_100761-101212__100761_Remember-the-Titans-Movie-Promo-WB-WPIX-11_2000-11-02.ia.mp4", "Remember the Titans" },
            { "bumps/ny_wpix/NJY-011_142641-143089__142641_Charlies-Angels-Movie-Promo-WB-WPIX-11_2000-11-03.ia.mp4", "Charlie's Angels" },
            { "bumps/ny_wpix/NJY-011_186607-186753__186607_Seventh-Heaven-TV-Promo-WB-WPIX-11_2000-11-04.ia.mp4", "Seventh Heaven" },
            { "bumps/ny_wpix/NJY-011_394438-394884__394438_Meet-the-Parents-Movie-Promo-WB-WPIX-11_2000-11-09.ia.mp4", "Meet the Parents" },
            { "bumps/ny_wpix/NJY-011_475435-475730__475435_Sabrina-The-Teenage-Witch-Promo-Clip-WB-WPIX-11_2000-11-10.mp4", "Sabrina the Teenage Witch" },
            { "bumps/ny_wpix/NJY-011_500880-501475__500880_Pretty-Woman-Movie-Promo-Clip-WB-WPIX-11_2000-11-11.ia.mp4", "Pretty Woman" },
            { "bumps/ny_wpix/NJY-011_825394-825842__825394_Movie-Promo-Meet-the-Parents-Comedy-Film-Trailer-WB-WPIX-11_2000-11-22.ia.mp4", "Meet the Parents" },
            { "bumps/ny_wpix/NJY-011_835988-836888__835988_Movie-Promo-Meet-the-Parents-Trailer-WB-WPIX-11_2000-11-21.ia.mp4", "Meet the Parents" },
            { "bumps/ny_wpix/Timon_Pumbaa_promo_w_Bill_Nye_WPIX-11_1995__Timon & Pumbaa promo w_Bill Nye (WPIX-11, 1995)-m1x5UD-aaa4.mp4", "Timon & Pumbaa" },
            { "bumps/saturday_morning/FostersHomePromo__FOSTER_S UMBRELLA.mp4", "Foster's Home for Imaginary Friends" },
            { "bumps/scifi_fantasy/TheGreenSlime1968Sci-fiMovieTrailer__TheGreenSlime1968Trailer.mp4", "The Green Slime" },
            { "bumps/scifi_fantasy/TheGreenSlime1968Sci-fiMovieTrailer__TheGreenSlime1968Trailer_512kb.mp4", "The Green Slime" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E01 Where Is Everybody).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E02 One For The Angels).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E03 Mr. Denton On Doomsday).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E04 The Sixteen-Millimeter Shrine).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E05 Walking Distance).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E06 Escape Clause).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E07 The Lonely).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E08 Time Enough At Last).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E09 Perchance To Dream).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E10 Judgment Night).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E02 The Man In The Bottle).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E03 Nervous Man In A Four Dollar Room).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E04 A Thing About Machines).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E05 The Howling Man).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E06 Eye Of The Beholder).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E07 Nick Of Time).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E09 The Trouble With Templeton).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E10 A Most Unusual Camera).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E11 The Night Of The Meek).mp4", "The Twilight Zone" },
            { "bumps/scifi_fantasy/tz_promos_s2_1960-61__Twilight Zone promo (S2E12 Dust).mp4", "The Twilight Zone" },
            { "bumps/shared/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Bewitched Promo 2 (Halloween).mp4", "Bewitched" },
            { "bumps/shared/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Bewitched Promo.mp4", "Bewitched" },
            { "bumps/shared/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Car 54 Where Are You Promo 2.mp4", "Car 54, Where Are You?" },
            { "bumps/shared/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Car 54 Where Are You Promo 3.mp4", "Car 54, Where Are You?" },
            { "bumps/shared/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Car 54 Where Are You Promo 4.mp4", "Car 54, Where Are You?" },
            { "bumps/shared/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Car 54 Where Are You Promo.mp4", "Car 54, Where Are You?" },
            { "bumps/shared/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Dick Van Dyke Show Promo (Mel Coolie).mp4", "The Dick Van Dyke Show" },
            { "bumps/shared/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Dick Van Dyke Show Promo 2.mp4", "The Dick Van Dyke Show" },
            { "bumps/sitcom_network/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Alfred Hitchcock Presents (Tv Land Weather).mp4", "Alfred Hitchcock Presents" },
            { "bumps/sitcom_network/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Bewitched Baseball Promo (Halloween).mp4", "Bewitched" },
            { "bumps/sitcom_network/nick-at-nite-IDs-Bumpers-Commercials__Nick At Nite - Bewitched Promo (Halloween).mp4", "Bewitched" },
            { "bumps/star_trek/2000-promo-for-star-trek-the-next-generation__2000 promo for Star Trek - The Next Generation.ia.mp4", "Star Trek: The Next Generation" },
            { "bumps/star_trek/7kvwMMu8Ugs - Star Trek The Next Generation (1990) Promo - Fox - WZDX 54 - Huntsville, Alabama.mp4", "Star Trek: The Next Generation" },
            { "bumps/star_trek/KPqLNIXWLG4 - 1987 - ST - TNG Promo.mp4", "Star Trek: The Next Generation" },
            { "bumps/star_trek/NP0kNI2snYA - 1996 WGNT Promo (Star Trek： Deep Space Nine).mp4", "Star Trek: Deep Space Nine" },
            { "commercials/December 31 - January 2/1980s/1980s - new-years - Beauty and the Beast Promo (from kcbs-1980s reel spot 12).mp4", "Beauty and the Beast" },
            { "commercials/December 31 - January 2/1980s/1980s - new-years - Dennis the Menace Promo (from kcbs-1980s reel spot 05).mp4", "Dennis the Menace" },
            { "commercials/December 31 - January 2/1980s/1980s - new-years - KCBS 2 Beauty and the Beast Promo (from kcbs-1980s reel spot 17).mp4", "Beauty and the Beast" },
            { "commercials/December 31 - January 2/1980s/1980s - new-years - Kate and Allie Promo (from kcbs-1980s reel spot 13).mp4", "Kate & Allie" },
            { "commercials/December 31 - January 2/1980s/1980s - new-years - Peanuts Animated Special Promo (from kcbs-1980s reel spot 04).mp4", "Peanuts animated special" },
            { "commercials/December 31 - January 2/1980s/1980s - new-years - Twists of Fate Movie Promo (from kndo-nbc-1980s reel spot 07).mp4", "Twists of Fate" },
            { "commercials/December 31 - January 2/1980s/1980s - new-years - Wheel of Fortune Promo (from kndo-nbc-1980s reel spot 10).mp4", "Wheel of Fortune" },
            { "commercials/December 31 - January 2/1990s/1990s - new-years - 3rd Rock from the Sun Promo (from wndu-nbc-1998 reel spot 06).mp4", "3rd Rock from the Sun" },
            { "commercials/December 31 - January 2/1990s/1990s - new-years - ER Promo (from wndu-nbc-1998 reel spot 10).mp4", "ER" },
            { "commercials/December 31 - January 2/1990s/1990s - new-years - The Pretender Promo (from wndu-nbc-1998 reel spot 09).mp4", "The Pretender" },
            { "commercials/July 1 - July 4/1980s/1980s - fourth of july - Rita Lynn 20-20 Promo (from wsjv-28-abc-1985 reel spot 06).mp4", "20/20" },
            { "commercials/July 1 - July 4/1980s/1980s - fourth of july - Rita Lynn 20-20 Promo 2 (from wsjv-28-abc-1985 reel spot 09).mp4", "20/20" },
            { "commercials/July 1 - July 4/1980s/1980s - fourth of july - Rita Lynn World News Tonight Promo (from wsjv-28-abc-1985 reel spot 05).mp4", "World News Tonight" },
            { "commercials/July 1 - July 4/1990s/1990s - fourth of july - A Friend Indeed Promo (from usa-network-1990s reel spot 05).mp4", "A Friend Indeed" },
            { "commercials/July 1 - July 4/1990s/1990s - fourth of july - A Friend Indeed Promo 2 (from usa-network-1990s reel spot 07).mp4", "A Friend Indeed" },
            { "commercials/July 1 - July 4/1990s/1990s - fourth of july - Blue Sky Promo (from usa-network-1990s reel spot 09).mp4", "Blue Sky" },
            { "commercials/July 1 - July 4/1990s/1990s - fourth of july - Forrest Gump Promo (from usa-network-1990s reel spot 08).mp4", "Forrest Gump" },
            { "commercials/July 1 - July 4/1990s/1990s - fourth of july - Rambo Promo (from usa-network-1990s reel spot 10).mp4", "Rambo" },
            { "commercials/October/1970s/1970s - halloween - ABC Network - The Paul Lynde Halloween Special (Promo, 1976).mp4", "The Paul Lynde Halloween Special" },
            { "commercials/ny_wnbc/wnbc-commercials-and-promos-1993-05-offair-vhs_spot060.mp4", "Love Connection" },
            { "commercials/ny_wnbc/wnbc-commercials-and-promos-1993-05-offair-vhs_spot082.mp4", "Cheers" },
            { "commercials/ny_wnbc/wnbc-commercials-and-promos-1993-05-offair-vhs_spot087.mp4", "Cheers" },
            { "commercials/ny_wpix/NJY-011_339611-340510__339611_Billy-Elliot-Movie-Promo-Commercial-WB-WPIX-11_2000-11-08.mp4", "Billy Elliot" },
            { "commercials/ny_wpix/NJY-011_470019-470466__470019_Billy-Elliot-Movie-Promo-Commercial-WB-WPIX-11_2000-11-10.mp4", "Billy Elliot" },
            { "commercials/ny_wpix/NJY-011_49154-50056__49154_Billy-Elliot-Movie-Promo-Commercial-WB-WPIX-11_2000-11-01.mp4", "Billy Elliot" },
            { "commercials/ny_wpix/NJY-011_605045-605951__605045_Men-of-Honor-Film-Promo-Commercial-WB-WPIX-11_2000-11-14.ia.mp4", "Men of Honor" },
            { "commercials/ny_wpix/NJY-011_607760-608207__607760_The-Grinch-Movie-Promo-Commercial-WB-WPIX-11_2000-11-14.mp4", "How the Grinch Stole Christmas" },
            { "commercials/ny_wpix/NJY-011_644619-645070__644619_Rugrats-in-Paris-The-Movie-Promo-Commercial-WB-WPIX-11_2000-11-15.ia.mp4", "Rugrats in Paris: The Movie" },
            { "commercials/ny_wpix/NJY-011_682691-683586__682691_The-Grinch-Movie-Promo-Commercial-WB-WPIX-11_2000-11-15.mp4", "How the Grinch Stole Christmas" },
            { "commercials/ny_wpix/NJY-011_711429-712330__711429_The-Grinch-Movie-Promo-Commercial-WB-WPIX-11_2000-11-16.ia.mp4", "How the Grinch Stole Christmas" },
            { "commercials/ny_wpix/NJY-011_763389-763845__763389_Gladiator-Movie-Promo-Commercial-WB-WPIX-11_2000-11-20.mp4", "Gladiator" },
            { "commercials/shared/1970s/1970s - ABC TV Animal World Promo Commercial 1970 Trimmed.mp4", "Animal World" },
            { "commercials/shared/USATVCommercialCollection__1960s - Outer Limits promos.mp4", "The Outer Limits" },
            { "commercials/shared/USATVCommercialCollection__1960s - Twilight Zone Promo.mp4", "The Twilight Zone" },
            { "commercials/shared/USATVCommercialCollection__1966 - The Green Hornet Promos.mp4", "The Green Hornet" },
            { "commercials/shared/USATVCommercialCollection__1966 - The Pruitts of Southhampton promo.mp4", "The Pruitts of Southampton" },
            { "commercials/shared/USATVCommercialCollection__1967 - The Man from UNCLE promos.mp4", "The Man from U.N.C.L.E." },
            { "commercials/star_trek/9fEtPK91s54 - Star Trek： The Next Generation commercial (1995).mp4", "Star Trek: The Next Generation" },
            { "commercials/star_trek/aejyQGEqQCA - Star Trek The Next Generation ｜ Promo ｜ 1991 ｜ WZDX Fox 54 ｜ Huntsville Alabama.mp4", "Star Trek: The Next Generation" },
            { "bumps/ny_wcbs/NJY-008_102146-102336__102146_Brooklyn-Bridge-Return-Bumper-CBS-WCBS-2_1991-11-06.ia.mp4", "Brooklyn Bridge" },
        };

        /// <summary>Number of built-in tagged clips.</summary>
        public static int BuiltInCount => BuiltIn.Count;

        /// <summary>Titles named by the built-in list.</summary>
        public static IEnumerable<string> BuiltInTitles => BuiltIn.Values;

        /// <summary>True for any promo-for tag, also one without a title.</summary>
        public static bool IsPromoTag(string tag)
        {
            var t = (tag ?? string.Empty).Trim();
            return t.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase)
                && (t.Length == TagPrefix.Length || t[TagPrefix.Length] == ':' || t[TagPrefix.Length] == '=' || char.IsWhiteSpace(t[TagPrefix.Length]));
        }

        /// <summary>Title from an Emby tag list, or null.</summary>
        public static string TitleFromTags(IEnumerable<string> tags)
        {
            if (tags == null)
            {
                return null;
            }
            foreach (var raw in tags)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }
                var t = raw.Trim();
                if (!IsPromoTag(t))
                {
                    continue;
                }
                var rest = t.Substring(TagPrefix.Length);
                rest = rest.TrimStart(':', '=', ' ').Trim();
                if (rest.Length > 0)
                {
                    return rest;
                }
            }
            return null;
        }

        /// <summary>Built-in title for a clip path, matched on the path relative to the filler library root. Null when not listed.</summary>
        public static string TitleFromPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            var p = path.Replace('\\', '/');
            foreach (var kv in BuiltIn)
            {
                if (p.EndsWith("/" + kv.Key, StringComparison.OrdinalIgnoreCase) || string.Equals(p, kv.Key, StringComparison.OrdinalIgnoreCase))
                {
                    return kv.Value;
                }
            }
            return null;
        }

        /// <summary>Resolve the promoted title: Emby tag first, then built-in list.</summary>
        public static string Resolve(string path, IEnumerable<string> tags)
        {
            return TitleFromTags(tags) ?? TitleFromPath(path);
        }

        /// <summary>Lowercase letters and digits only, leading "the " dropped and "&amp;" read as "and", so "The Twilight Zone" == "twilight zone".</summary>
        public static string Normalize(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return string.Empty;
            }
            var sb = new StringBuilder();
            foreach (var ch in s.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(char.ToLowerInvariant(ch));
                }
                else if (ch == '&')
                {
                    sb.Append(" and ");
                }
                else
                {
                    sb.Append(' ');
                }
            }
            var words = sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var joined = string.Join(" ", words);
            if (joined.StartsWith("the ", StringComparison.Ordinal))
            {
                joined = joined.Substring(4);
            }
            return joined.Replace(" ", string.Empty);
        }

        /// <summary>True when the program is the show or movie named by <paramref name="promoTitle"/>.</summary>
        public static bool Matches(string promoTitle, LiveTvContentItem program)
        {
            if (program == null)
            {
                return false;
            }
            var want = Normalize(promoTitle);
            if (want.Length == 0)
            {
                return false;
            }
            if (!string.IsNullOrEmpty(program.SeriesName) && Normalize(program.SeriesName) == want)
            {
                return true;
            }
            // Movies (and episodes without a series name) match on the title.
            if (string.IsNullOrEmpty(program.SeriesName) && Normalize(program.Title) == want)
            {
                return true;
            }
            if (program.IsMovie && Normalize(program.Title) == want)
            {
                return true;
            }
            return false;
        }

        /// <summary>True when the clip is tagged as a show-specific promo.</summary>
        public static bool IsTagged(FillerClip clip)
        {
            return clip != null && !string.IsNullOrEmpty(clip.PromotedTitle);
        }
    }
}
