package app.quacktv.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Test

class XtreamTest {
    private val account = XtreamAccount("http://127.0.0.1:8795", "demo", "demo")
    private val now = 1_800_000_000L

    // The fake provider's answers: untidy on purpose.
    private fun sample(name: String) = javaClass.getResourceAsStream("/xtream/$name.json")!!
    private fun text(json: String) = json.byteInputStream()

    @Test fun theSourceIsAnOrdinaryAddressAndComesBack() {
        val odd = XtreamAccount("https://host.example:8080/panel", "a b&c", "p+ss/ü*~")
        assertEquals("https://host.example:8080/panel/player_api.php?username=a%20b%26c&password=p%2Bss%2F%C3%BC%2A~", odd.source)
        assertEquals(odd, XtreamAccount.parse(odd.source))
        assertEquals("https://host.example:8080/panel/xmltv.php?username=a%20b%26c&password=p%2Bss%2F%C3%BC%2A~", odd.guide)
    }

    @Test fun onlyTheApiAddressIsAnXtreamSource() {
        for (other in listOf(
            "http://h/get.php?username=u&password=p&type=m3u_plus", "http://h/list.m3u", "http://h/player_api.php",
            "http://h/player_api.php?username=u", "content://x/player_api.php?username=u&password=p", "",
        )) assertNull(other, XtreamAccount.parse(other))
    }

    @Test fun takesWhatPeopleType() {
        fun server(typed: String) = XtreamAccount.from(typed, "u", "p")?.server
        assertEquals("http://host:8080", server("host:8080"))
        assertEquals("http://host:8080", server(" http://host:8080/ "))
        assertEquals("http://host/panel", server("http://host/panel/player_api.php?username=x&password=y"))
        assertEquals("http://host", server("host/get.php?username=x&password=y&type=m3u"))
        assertNull(server("ftp://host"))
        assertNull(server(""))
        assertNull(XtreamAccount.from("host", "", "p"))
        assertNull(XtreamAccount.from("host", "u", ""))
    }

    // The same inputs and results as the desktop apps' tests.
    @Test fun agreesWithTheDesktopApps() {
        val typed = XtreamAccount.from(" example.com:8080/panel/ ", "me@x", "a b&c=d/e?")!!
        assertEquals("http://example.com:8080/panel/player_api.php?username=me%40x&password=a%20b%26c%3Dd%2Fe%3F", typed.source)
        assertEquals("7d384affb4fe2690d83e15885f11a266", XtreamAccount.from("http://EXAMPLE.com", "u", "p")!!.key("live", "101"))
        assertEquals("c3eea2a4119622314496b2574c4f2432", XtreamAccount.from("https://example.com:8080/x", "v", "q")!!.key("episode", "401"))
    }

    // The desktop apps derive the same text; the expected values are sha256("xtream\nhost:port\nkind\nid"), 16 bytes.
    @Test fun channelKeysDoNotDependOnTheLogin() {
        val other = account.copy(user = "someone", password = "else")
        assertEquals("22d26618a988f4e51312e528c3b8e02b", account.key("live", "101"))
        assertEquals(account.key("live", "101"), other.key("live", "101"))
        assertEquals("4d31c51e1ef82ad3cf9ee3e788b7ce54", account.key("episode", "401"))
        assertEquals("972d19d4cf617c68c3bdc535863aa739", XtreamAccount("http://Example.com", "u", "p").key("live", "1"))
    }

    @Test fun tellsARefusedLoginFromAnExpiredOne() {
        XtreamReader.checkLogin(sample("login"), now)
        fun message(answer: java.io.InputStream) =
            assertThrows(PlaylistException::class.java) { XtreamReader.checkLogin(answer, now) }.message
        assertEquals("This account has expired.", message(sample("login-expired")))
        assertEquals("This account has expired.", message(text("""{"user_info":{"auth":1,"status":"Active","exp_date":1000}}""")))
        val refused = "The server refused the login. Check the username and password."
        assertEquals(refused, message(sample("login-refused")))
        assertEquals(refused, message(text("""{"user_info":{"auth":1,"status":"Banned"}}""")))
        assertEquals(refused, message(text("{}")))
        for (answer in listOf("<html>no</html>", "", "[1,2]"))
            assertEquals("This server does not answer like an Xtream server.", message(text(answer)))
    }

    @Test fun readsTheUntidyLists() {
        val groups = XtreamReader.categories(sample("live-categories"))
        assertEquals(mapOf("1" to "News", "2" to "Sport"), groups)
        val live = XtreamReader.live(account, groups, sample("live")).toList()
        assertEquals(listOf("Fake News", "Fake Sport", "No Number"), live.map { it.name })
        assertEquals(listOf("1", "2", null), live.map { it.channelNumber })
        assertEquals(listOf("News", "Sport", null), live.map { it.group })
        assertEquals(listOf("news.fake", null, null), live.map { it.tvgId })
        assertEquals(listOf(null, null, null), live.map { it.logo })
        assertEquals("http://127.0.0.1:8795/live/demo/demo/101.ts", live[0].url)
        assertEquals(account.key("live", "102"), live[1].key)

        val films = XtreamReader.films(account, XtreamReader.categories(sample("vod-categories")), sample("vod")).toList()
        assertEquals(3, films.size)
        assertEquals("http://127.0.0.1:8795/movie/demo/demo/201.mp4", films[0].url)
        // A picture address relative to the server.
        assertEquals("http://127.0.0.1:8795/poster.png", films[0].logo)
        assertEquals(Kind.VOD, films[0].kind)
        assertEquals("Action", films[0].group)
        assertEquals(account.key("movie", "201"), films[0].key)
    }

    @Test fun nothingAtAllIsAnEmptyList() {
        for (answer in listOf("[]", "false", "null", "{}", "", "  ")) assertEquals(answer, emptyList<Any>(), XtreamReader.live(account, emptyMap(), text(answer)).toList())
    }

    @Test fun anUnreadableAnswerIsAnError() {
        for (answer in listOf("<html>", """{"user_info":{"auth":0}}""", """[{"stream_id":1},""", "true"))
            assertEquals(answer, "The server sent an unreadable answer.",
                assertThrows(PlaylistException::class.java) { XtreamReader.live(account, emptyMap(), text(answer)).toList() }.message)
    }

    @Test fun hostileIdsNeverReachAnAddress() {
        val answer = """[{"stream_id":"../../x","name":"a"},{"stream_id":"1?x=2","name":"b"},{"name":"c"},7,null,
            {"stream_id":5,"container_extension":"mp4/../..","name":{"no":"object"}}]"""
        val films = XtreamReader.films(account, emptyMap(), text(answer)).toList()
        assertEquals(listOf("http://127.0.0.1:8795/movie/demo/demo/5.mp4"), films.map { it.url })
        assertEquals("5", films[0].name)
    }

    @Test fun aShowIsARowThatCannotBePlayed() {
        val shows = XtreamReader.shows(account, XtreamReader.categories(sample("series-categories")), sample("series")).toList()
        assertEquals(listOf("The Fake Show", "Empty Show"), shows.map { it.name })
        assertEquals(listOf("", ""), shows.map { it.url })
        assertEquals(listOf("The Fake Show", "Empty Show"), shows.map { it.series })
        assertEquals(listOf("300", "301"), shows.map { it.showId })
        assertEquals(listOf("Comedy", null), shows.map { it.group })
        assertEquals(listOf("http://127.0.0.1:8795/poster.png", null), shows.map { it.logo })
        assertEquals(listOf(Kind.VOD, Kind.VOD), shows.map { it.kind })
        assertEquals(account.key("series", "300"), shows[0].key)
    }

    @Test fun readsTheEpisodesOfAShow() {
        val episodes = XtreamReader.episodes(account, "300", "The Fake Show", sample("series-info"))
        assertEquals(listOf(1 to 1, 1 to 2, 2 to 1), episodes.map { it.season to it.episode })
        assertEquals("The Fake Show - S01E01", episodes[0].name)
        assertEquals("http://127.0.0.1:8795/series/demo/demo/401.mp4", episodes[0].url)
        assertEquals(account.key("episode", "401"), episodes[0].key)
        assertEquals(listOf("The Fake Show" to "300"), episodes.map { it.series to it.showId }.distinct())
        assertEquals(listOf(Kind.VOD), episodes.map { it.kind }.distinct())
        assertEquals(emptyList<Any>(), XtreamReader.episodes(account, "301", "Empty Show", sample("series-info-empty")))
    }

    @Test fun readsUntidyEpisodes() {
        fun read(json: String) = XtreamReader.episodes(account, "9", "Show", text(json))
        // Seasons as a list of lists, no season field, no title, no extension, out of order, and junk.
        val untidy = read(
            """{"seasons":[1],"episodes":[[{"id":2,"episode_num":"2","season":"3"},{"id":1,"episode_num":1,"season":3}],
            [{"id":"../x"},7,null]],"info":[]}""",
        )
        assertEquals(listOf("Show S03E01", "Show S03E02"), untidy.map { it.name })
        assertEquals("http://127.0.0.1:8795/series/demo/demo/1.mp4", untidy[0].url)
        // The season is the object's key when the episode does not say.
        assertEquals(listOf(4), read("""{"episodes":{"4":[{"id":1}]}}""").map { it.season })
        for (empty in listOf("{}", """{"episodes":null}""", """{"episodes":[]}""", "[]", "false", ""))
            assertEquals(empty, emptyList<Any>(), read(empty))
        assertThrows(PlaylistException::class.java) { read("<html>") }
        assertThrows(PlaylistException::class.java) { read("""{"episodes":{"1":[{"id":1},""") }
    }

    @Test fun theLoginNeverReachesALog() {
        val secret = XtreamAccount("http://host:8080/panel", "alice", "s3cret")
        val lines = listOf(
            secret.source, secret.guide, secret.call("get_live_streams"),
            XtreamReader.live(secret, emptyMap(), text("""[{"stream_id":1}]""")).single().url,
            "http://host/movie/alice/s3cret/2.mp4", "http://host/series/alice/s3cret/3.mkv",
            "GET /player_api.php?username=alice&password=s3cret failed", "GET /live/alice/s3cret/1.ts",
        )
        for (line in lines) {
            val safe = Redactor.redact("error: $line!")
            assertFalse(safe, "alice" in safe)
            assertFalse(safe, "s3cret" in safe)
        }
    }
}
