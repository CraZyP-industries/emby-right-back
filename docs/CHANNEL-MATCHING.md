# Automatic channel matching

Channel matching uses only the local library. It does not send titles, studios, or provider ids outside the server.

## Order

1. The built-in title catalog, including year ranges for reused names and network changes.
2. Provider ids such as Tvdb or Imdb, used as a stable local key.
3. Every studio and network name on the series and episode, together with the air year. The first name in the studio list is not trusted. *The Dukes of Hazzard* can list ABC Family before CBS. *The Dick Van Dyke Show* can list YouTube as well as CBS. *DuckTales* can list Disney Channel. *American Gladiators* can list USA Network.
4. If the home is still unclear, a series stays off every branded channel and is listed as needing a channel. A movie with no first-aired network can still air on a movie channel and on an independent channel that carries movies. Once it has that home, it is not listed as needing a channel.

A network cannot be the origin if it did not exist when the title premiered. Launch years live in `src/RightBack.Core/LiveTv/Data/network-eras.v1.json`.

## Settings

The settings page lists each show, the channel, a plain-language reason, and the confidence. You can change the channel or return it to automatic. An owner choice wins and survives rescans and updates.

`GET /RightBack/LiveTv/ChannelMatches` returns the list. `POST /RightBack/LiveTv/ChannelMatches/Override` saves a choice. `POST /RightBack/LiveTv/ChannelMatches/Automatic` returns a title to automatic matching.

A library change refreshes matches on the next guide or channel-list rebuild. Matching runs in batches of 200 titles and stays on the server.
