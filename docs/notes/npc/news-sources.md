# News sources and their terms (#2347)

Checked Dec 15 2026, the feeds by request and the terms on the publisher's own pages unless a row says otherwise.
Not legal advice. The rule: **a source is on only when its terms clearly allow reuse**. A grey one is off until its
publisher says yes in writing; a forbidden one is not built. The service: `npc/news-service`.

## Used

| Source | What it gives | Terms | Account | Limits |
|---|---|---|---|---|
| **SLF avalanche bulletin**, `https://aws.slf.ch/api/bulletin/caaml/en/geojson` (CAAML v6, English, ETag, 2.4 MB) | danger level and problems per warning region, about 17:00 and 08:00, with `nextUpdate` | CC BY 4.0, source and link to slf.ch (slf.ch, SLF data service) | no | none stated; asks not to overload it |
| **MeteoSwiss forecast**, STAC `ch.meteoschweiz.ogd-local-forecasting` on data.geo.admin.ch (one CSV per parameter and hourly run) | the day's low, high and rain for ~6000 places | CC BY 4.0, "Source: MeteoSwiss"; never suggest they endorse the game | no | none stated; conditional requests asked for |
| **MeteoSwiss stations**, `https://data.geo.admin.ch/ch.meteoschweiz.messwerte-aktuell/VQHA80.csv` + `ogd-smn_meta_stations.csv` | strong gusts (`fu3010z1`, km/h), every 10 min, UTC | same | no | same |
| **Basel-Stadt events**, dataset `100419` on data.bs.ch (St. Jakob stadium and halls) | name, hall, date, time | CC BY 4.0 | no | none stated |
| **opentransportdata.swiss SIRI-SX**, `https://api.opentransportdata.swiss/la/siri-sx-unplanned` | live rail, bus and lift disruptions | open use, name opentransportdata.swiss | **free key**, the owner's to make | 2 requests a minute, 3000 a day |

## Built, off until the publisher agrees (`NEWS_ALLOW`)

| Source | Why it is off |
|---|---|
| **SED earthquakes**, `https://eida.ethz.ch/fdsnws/event/1/query?format=text` | the SED disclaimer allows copying for private, scientific and non-commercial use and citing with the source; no data licence found. Ask SED_data_access@sed.ethz.ch |
| **Police Vaud**, `https://www.vd.ch/djes/polcant/medias/communiques-de-presse/flux.rss` | vd.ch asks for the rights holder's authorisation for public or commercial use |
| **Police Valais**, `https://www.policevalais.ch/feed/` | no legal notice found |

## Not built

- **swissinfo**: the RSS feeds are gone (HTTP 410), and the terms are for private use without written consent.
- **SRG SSR developer portal**: the terms (May 2024, 3.1) allow research and development only, no commercial use, no
  passing raw data on (3.3). A contract is possible: api@srgssr.ch.
- **SRF, RTS, RSI RSS**: the feeds answer, but RTS's says private use only and RSI's all rights reserved. SRG's own terms page
  refused our request (403), so it was **not read**. `robots.txt` of SRF and RTS shuts out AI crawlers by name.
- **Teletext**: `https://api.teletext.ch` answers without a key, but it is undocumented and no terms were found.
- **news.admin.ch**: an RSS works (`newsd.admin.ch/newsd/feeds/rss?lang=de&org-nr=1`); admin.ch's legal page asks for
  written consent to reproduce. Titles only, so a fact would be the title reworded: nothing to check it against.
- **Other cantonal police** (ZH, BE, GE, TI, GR, SG, LU, AG, BS): no press-release feed found. Not every site was verified.
- **MeteoSwiss warnings**: not in the open data (announced for the end of 2026 at the earliest). **MeteoAlarm** carries them, CC BY 4.0
  with extra duties: the unmodified text beside any change, the issue time, a link, a delay note, at most 10 minutes late. An NPC's
  reworded line cannot meet them. **naturgefahren.ch**: no feed found.
- **SBB `rail-traffic-information`** (data.sbb.ch): open and keyless, but **frozen since Nov 17 2026**. SIRI-SX is the live one.
- **ASTRA road traffic** (opentransportdata.swiss, DATEX II): needs a key renewed every six months, and forbids passing
  raw data on by machine. Wanted for #2348's jams: ask verkehrsdaten-plattform@astra.admin.ch whether facts drawn from it may reach players.
- **Alertswiss**: CC BY-NC-SA and written consent; only the website's own backend JSON, no published API.
- **MySwitzerland, Zürich Tourism, Guidle**: a key, a block or no API; terms not read.

## What this means

- **No fires, accidents or crimes by default**: only police and press report them, and none of those allow it today. One
  yes from a cantonal police turns the built parser on.
- Free or not matters: Alertswiss and SED tie reuse to non-commercial use.
- Facts are not copied text: we keep kind, place, time and numbers in our own words, and the page's address for a person to check.
