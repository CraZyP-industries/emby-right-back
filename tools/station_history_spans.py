"""Project-authored public-record call-sign and affiliation spans.

Years are inclusive calendar years. endYear None means current.
Current spans must match the built-in LineupResolver call sign and network.
Call-sign dates come from FCC CDBS/LMS history, FCC history cards, and FCC
significantly-viewed former-call notes. Affiliation splits are included only
when an FCC record supports the year. Unverified years are omitted.
"""

# marketCode -> virtual channel -> history spans
HISTORY = {
    803: {
        "2": [
            {"callSign": "KTSL", "network": "CBS", "startYear": 1950, "endYear": 1960,
             "source": "project-authored",
             "notes": "FCC history cards: first commercial operation as KTSL on 1950-10-09."},
            {"callSign": "KNXT", "network": "CBS", "startYear": 1961, "endYear": 1983,
             "source": "project-authored",
             "notes": "FCC CDBS lists KNXT before KCBS-TV. FCC significantly viewed list: KCBS-TV formerly KNXT."},
            {"callSign": "KCBS", "network": "CBS", "startYear": 1984, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC LMS call KCBS-TV from 1984-04-02; display call KCBS matches the built-in lineup."},
        ],
        "4": [
            {"callSign": "KRCA", "network": "NBC", "startYear": 1954, "endYear": 1961,
             "source": "project-authored",
             "notes": "FCC history cards: KRCA 1954-10-18; KNBC effective 1962-11-11."},
            {"callSign": "KNBC", "network": "NBC", "startYear": 1962, "endYear": None,
             "source": "fcc-lms"},
        ],
        "5": [
            {"callSign": "KTLA", "network": "CW", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. WB and earlier independent years were not split."},
        ],
        "7": [
            {"callSign": "KABC", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Pre-CDBS KECA-TV years were not added."},
        ],
        "9": [
            {"callSign": "KHJ-TV", "network": "IND", "startYear": 1948, "endYear": 1988,
             "source": "project-authored",
             "notes": "FCC history cards: first operation 1948-08-13 as KHJ-TV. FCC significantly viewed list: KCAL-TV formerly KHJ."},
            {"callSign": "KCAL", "network": "IND", "startYear": 1989, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC LMS call KCAL-TV from 1989-12-02; display call KCAL matches the built-in lineup."},
        ],
        "11": [
            {"callSign": "KTTV", "network": "IND", "startYear": None, "endYear": 1985,
             "source": "project-authored"},
            {"callSign": "KTTV", "network": "FOX", "startYear": 1986, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC 92D-40: Fox acquired KTTV on 1986-03-06."},
        ],
        "13": [
            {"callSign": "KCOP", "network": "MNT", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. UPN years were not split."},
        ],
    },
    602: {
        "2": [
            {"callSign": "WBBM", "network": "CBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "5": [
            {"callSign": "WMAQ", "network": "NBC", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "7": [
            {"callSign": "WLS", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "9": [
            {"callSign": "WGN", "network": "IND", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists WGN as IND. Later CW years were not split."},
        ],
        "11": [
            {"callSign": "WTTW", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "32": [
            {"callSign": "WFLD", "network": "IND", "startYear": None, "endYear": 1985,
             "source": "project-authored"},
            {"callSign": "WFLD", "network": "FOX", "startYear": 1986, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC 92D-40: Fox acquired WFLD-TV in the same 1986 transaction as KTTV."},
        ],
    },
    504: {
        "3": [
            {"callSign": "KYW", "network": "CBS", "startYear": 1965, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC history cards: Westinghouse Philadelphia KYW-TV effective 1965-06-19. Pre-1965 WRCV-TV years and the 1995 NBC/CBS affiliation swap year were not added."},
        ],
        "6": [
            {"callSign": "WPVI", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Pre-CDBS WFIL years were not added."},
        ],
        "10": [
            {"callSign": "WCAU", "network": "NBC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. The 1995 CBS/NBC affiliation swap year was not added."},
        ],
        "17": [
            {"callSign": "WPHL", "network": "MNT", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists WPHL as MNT. WB years were not split."},
        ],
        "29": [
            {"callSign": "WTAF", "network": "IND", "startYear": None, "endYear": 1987,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WTXF from 1988-04-25. WTAF start year was not added."},
            {"callSign": "WTXF", "network": "FOX", "startYear": 1988, "endYear": None,
             "source": "fcc-lms",
             "notes": "Fox affiliation year before the 1988 call change was not split."},
        ],
        "35": [
            {"callSign": "WYBE", "network": "PBS", "startYear": 1984, "endYear": None,
             "source": "project-authored",
             "notes": "FCC LMS WYBE from 1984-02-08. Built-in lineup still lists WYBE; later WPPT call is omitted so current lookups stay unchanged."},
        ],
    },
    623: {
        "4": [
            {"callSign": "KDFW", "network": "FOX", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Pre-CDBS KRLD-TV years and the CBS/Fox affiliation-switch year were not added."},
        ],
        "5": [
            {"callSign": "WBAP-TV", "network": "NBC", "startYear": 1948, "endYear": 1973,
             "source": "project-authored",
             "notes": "FCC history cards: first operation 1948-09-27 as WBAP-TV; KXAS-TV effective 1974-11-25."},
            {"callSign": "KXAS", "network": "NBC", "startYear": 1974, "endYear": None,
             "source": "fcc-lms"},
        ],
        "8": [
            {"callSign": "WFAA", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "11": [
            {"callSign": "KTVT", "network": "CBS", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Independent years before CBS were not split."},
        ],
        "13": [
            {"callSign": "KERA", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
    },
    807: {
        "2": [
            {"callSign": "KTVU", "network": "FOX", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists KTVU as FOX. Independent years were not split."},
        ],
        "4": [
            {"callSign": "KRON", "network": "MNT", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists KRON as MNT. NBC and later independent years were not split."},
        ],
        "5": [
            {"callSign": "KPIX", "network": "CBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "7": [
            {"callSign": "KGO", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "9": [
            {"callSign": "KQED", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "11": [
            {"callSign": "KNTV", "network": "NBC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Earlier ABC years were not split."},
        ],
    },
    511: {
        "4": [
            {"callSign": "WRC", "network": "NBC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Pre-CDBS WNBW years were not added."},
        ],
        "5": [
            {"callSign": "WTTG", "network": "IND", "startYear": None, "endYear": 1985,
             "source": "project-authored"},
            {"callSign": "WTTG", "network": "FOX", "startYear": 1986, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC 92D-40: Fox acquired WTTG in the same 1986 transaction as KTTV."},
        ],
        "7": [
            {"callSign": "WJLA", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Pre-CDBS WMAL-TV years were not added."},
        ],
        "9": [
            {"callSign": "WTOP-TV", "network": "CBS", "startYear": None, "endYear": 1977,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS: WTOP-TV then WDVM-TV on 1978-06-26."},
            {"callSign": "WDVM-TV", "network": "CBS", "startYear": 1978, "endYear": 1985,
             "source": "project-authored"},
            {"callSign": "WUSA", "network": "CBS", "startYear": 1986, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC LMS WUSA from 1986-07-04. FCC 95-469 lists WUSA-TV as the CBS affiliate in Washington."},
        ],
        "20": [
            {"callSign": "WDCA", "network": "MNT", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists WDCA as MNT. Earlier independent and UPN years were not split."},
        ],
        "26": [
            {"callSign": "WETA", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
    },
    618: {
        "2": [
            {"callSign": "KPRC", "network": "NBC", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "8": [
            {"callSign": "KUHT", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "11": [
            {"callSign": "KHOU", "network": "CBS", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Pre-CDBS KGUL-TV years were not added."},
        ],
        "13": [
            {"callSign": "KTRK", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "20": [
            {"callSign": "KEON", "network": "IND", "startYear": 1980, "endYear": 1980,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS KEON from 1980-10-27; KTXH from 1981-11-16."},
            {"callSign": "KTXH", "network": "MNT", "startYear": 1981, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists KTXH as MNT. Independent and UPN years were not split."},
        ],
        "26": [
            {"callSign": "KRIV", "network": "IND", "startYear": None, "endYear": 1985,
             "source": "project-authored"},
            {"callSign": "KRIV", "network": "FOX", "startYear": 1986, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC 92D-40: Fox acquired KRIV-TV in the same 1986 transaction as KTTV."},
        ],
    },
    506: {
        "4": [
            {"callSign": "WBZ", "network": "CBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "5": [
            {"callSign": "WCVB", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Channel 5 WHDH-TV years before WCVB were not added."},
        ],
        "7": [
            {"callSign": "WNAC-TV", "network": "CBS", "startYear": None, "endYear": 1981,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WNAC-TV, then WNEV-TV on 1982-05-13. CBS affiliation is the long-standing channel 7 network before later unverified switches."},
            {"callSign": "WNEV-TV", "network": "CBS", "startYear": 1982, "endYear": 1989,
             "source": "project-authored"},
            {"callSign": "WHDH", "network": "IND", "startYear": 1990, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC LMS WHDH-TV from 1990-03-12. Current built-in lineup lists WHDH as IND. CBS-to-NBC and NBC-to-IND years were not split."},
        ],
        "25": [
            {"callSign": "WXNE", "network": "IND", "startYear": None, "endYear": 1986,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WXNE, then WFXT on 1987-01-19. FCC 92D-40: Fox parent acquired WXNE-TV on 1986-12-31."},
            {"callSign": "WFXT", "network": "FOX", "startYear": 1987, "endYear": None,
             "source": "fcc-lms"},
        ],
        "38": [
            {"callSign": "WSBK", "network": "MNT", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists WSBK as MNT. Independent and UPN years were not split."},
        ],
        "44": [
            {"callSign": "WGBX", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
    },
    524: {
        "2": [
            {"callSign": "WSB", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "5": [
            {"callSign": "WAGA", "network": "FOX", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. CBS years before Fox were not split."},
        ],
        "8": [
            {"callSign": "WGTV", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC LMS shows a brief WPBS call in March 1984; that same-month change is omitted."},
        ],
        "11": [
            {"callSign": "WXIA", "network": "NBC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC significantly viewed list notes WXIA-TV formerly WQXI. WQXI years were not added."},
        ],
        "17": [
            {"callSign": "WTCG", "network": "IND", "startYear": None, "endYear": 1978,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WTBS from 1979-08-27. FCC significantly viewed list: WTBS formerly WTCG."},
            {"callSign": "WTBS", "network": "IND", "startYear": 1979, "endYear": 2006,
             "source": "project-authored"},
            {"callSign": "WPCH", "network": "IND", "startYear": 2007, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC LMS WPCH-TV from 2007-10-01. Current built-in lineup lists WPCH as IND."},
        ],
        "46": [
            {"callSign": "WANX", "network": "IND", "startYear": None, "endYear": 1983,
             "source": "project-authored",
             "notes": "FCC LMS WANX-TV, then WGNX on 1984-03-15, WGCL-TV on 2000-07-04."},
            {"callSign": "WGNX", "network": "IND", "startYear": 1984, "endYear": 1999,
             "source": "project-authored",
             "notes": "CBS affiliation year for WGNX was not split."},
            {"callSign": "WGCL", "network": "CBS", "startYear": 2000, "endYear": None,
             "source": "project-authored",
             "notes": "Current built-in lineup lists WGCL. Later FCC call WANF is omitted so current lookups stay unchanged."},
        ],
    },
    505: {
        "2": [
            {"callSign": "WJBK", "network": "FOX", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. CBS years before Fox were not split."},
        ],
        "4": [
            {"callSign": "WWJ-TV", "network": "NBC", "startYear": None, "endYear": 1977,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WWJ-TV then WDIV-TV on 1978-07-27."},
            {"callSign": "WDIV", "network": "NBC", "startYear": 1978, "endYear": None,
             "source": "fcc-lms"},
        ],
        "7": [
            {"callSign": "WXYZ", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "20": [
            {"callSign": "WXON", "network": "IND", "startYear": None, "endYear": 1996,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WDWB from 1997-08-15; WMYD from 2006-05-07."},
            {"callSign": "WDWB", "network": "IND", "startYear": 1997, "endYear": 2005,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WDWB from 1997-08-15. WB affiliation years were not split."},
            {"callSign": "WMYD", "network": "MNT", "startYear": 2006, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists WMYD as MNT."},
        ],
        "56": [
            {"callSign": "WTVS", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "62": [
            {"callSign": "WGPR", "network": "IND", "startYear": None, "endYear": 1994,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WGPR-TV, then WWJ-TV on 1995-09-20."},
            {"callSign": "WWJ", "network": "CBS", "startYear": 1995, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC 95-469 records CBS acquisition of WGPR-TV. Display call WWJ matches the built-in lineup."},
        ],
    },
    528: {
        "2": [
            {"callSign": "WPBT", "network": "PBS", "startYear": None, "endYear": None,
             "source": "fcc-lms", "notes": "Current built-in lineup call sign."},
        ],
        "4": [
            {"callSign": "WTVJ", "network": "NBC", "startYear": None, "endYear": 1994,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS: channel 4 facility 47902 was WTVJ, then WFOR-TV on 1995-09-12."},
            {"callSign": "WFOR", "network": "CBS", "startYear": 1995, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC 95-469 lists WFOR-TV as a Westinghouse station. FCC LMS WFOR-TV from 1995-09-12."},
        ],
        "6": [
            {"callSign": "WCIX", "network": "IND", "startYear": None, "endYear": 1994,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WCIX, then WTVJ on 1995-09-12. Intermediate Fox/CBS years on WCIX were not split."},
            {"callSign": "WTVJ", "network": "NBC", "startYear": 1995, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC 95-469: Westinghouse-controlled entity acquired WTVJ-TV Miami on 1995-09-10."},
        ],
        "7": [
            {"callSign": "WCKT", "network": "NBC", "startYear": None, "endYear": 1982,
             "source": "project-authored",
             "notes": "FCC CDBS/LMS WCKT then WSVN on 1983-06-07."},
            {"callSign": "WSVN", "network": "FOX", "startYear": 1983, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup lists WSVN as FOX. NBC years after the 1983 call change were not split."},
        ],
        "10": [
            {"callSign": "WPLG", "network": "ABC", "startYear": None, "endYear": None,
             "source": "fcc-lms",
             "notes": "Current built-in lineup call sign. Pre-CDBS WLBW-TV years were not added."},
        ],
        "33": [
            {"callSign": "WBFS", "network": "MNT", "startYear": 1983, "endYear": None,
             "source": "fcc-lms",
             "notes": "FCC CDBS/LMS WBFS-TV from 1983-02-02. Current built-in lineup lists WBFS as MNT. Independent and UPN years were not split."},
        ],
    },
}
