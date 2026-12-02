/**
 * Nesia Downloader - Instagram JavaScript Extractor
 * Inspired by ArisaAkiyama/Yomic JavaScript engine architecture.
 *
 * Provides standalone in-process Instagram profile, post, story, and highlight extraction.
 */

var InstagramExtractor = (function() {

    function cleanUsername(target) {
        if (!target) return "";
        var cleaned = target.trim();
        // Remove query params
        var qIdx = cleaned.indexOf("?");
        if (qIdx !== -1) cleaned = cleaned.substring(0, qIdx);
        cleaned = cleaned.replace(/\/+$/, "");

        // If URL format: instagram.com/stories/username
        var mStories = cleaned.match(/(?:instagram\.com|instagr\.am|ddinstagram\.com|ig\.me)\/stories\/([A-Za-z0-9_.-]+)/i);
        if (mStories) {
            var sUser = mStories[1];
            if (sUser.toLowerCase() !== "highlights") {
                return sUser;
            }
        }

        // If URL format: instagram.com/username
        var match = cleaned.match(/(?:instagram\.com|instagr\.am|ddinstagram\.com|ig\.me)\/([A-Za-z0-9_.-]+)/i);
        if (match) {
            var cand = match[1];
            var lower = cand.toLowerCase();
            if (lower !== "p" && lower !== "reel" && lower !== "reels" && lower !== "tv" && 
                lower !== "stories" && lower !== "explore" && lower !== "direct" && lower !== "accounts") {
                return cand;
            }
        }

        var plain = cleaned.replace(/^@+/, "");
        if (plain.indexOf("/") !== -1) {
            var parts = plain.split("/").filter(function(p) { return p.length > 0; });
            if (parts.length > 0) {
                var last = parts[parts.length - 1];
                if (last && last.toLowerCase() !== "stories" && last.toLowerCase() !== "highlights") {
                    return last;
                }
            }
        }
        return plain;
    }

    function formatCookieHeader(sessionId) {
        if (!sessionId || sessionId.trim().length <= 5) return "";
        var sid = sessionId.trim();
        if (sid.indexOf("sessionid=") !== -1 || sid.indexOf(";") !== -1) {
            return sid;
        }
        var cookieStr = "sessionid=" + sid;
        if (sid.indexOf("%3A") !== -1) {
            var uid = sid.split("%3A")[0];
            cookieStr += "; ds_user_id=" + uid;
        }
        return cookieStr;
    }

    function unescapeHtmlEntities(str) {
        if (!str) return "";
        return String(str)
            .replace(/&#x([0-9a-fA-F]+);/g, function(match, hex) {
                var code = parseInt(hex, 16);
                if (code > 0xffff) {
                    code -= 0x10000;
                    return String.fromCharCode(0xd800 + (code >> 10), 0xdc00 + (code & 0x3ff));
                }
                return String.fromCharCode(code);
            })
            .replace(/&#([0-9]+);/g, function(match, dec) {
                var code = parseInt(dec, 10);
                if (code > 0xffff) {
                    code -= 0x10000;
                    return String.fromCharCode(0xd800 + (code >> 10), 0xdc00 + (code & 0x3ff));
                }
                return String.fromCharCode(code);
            })
            .replace(/&quot;/g, '"')
            .replace(/&apos;/g, "'")
            .replace(/&#039;/g, "'")
            .replace(/&#x27;/gi, "'")
            .replace(/&#064;/g, "@")
            .replace(/&#x2022;/gi, "•")
            .replace(/&lt;/g, "<")
            .replace(/&gt;/g, ">")
            .replace(/&amp;/g, "&");
    }

    function createHeaders(sessionId, referer) {
        var h = {
            "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
            "x-ig-app-id": "936619743392459",
            "x-asbd-id": "129477",
            "X-Requested-With": "XMLHttpRequest",
            "Accept": "*/*",
            "Referer": referer || "https://www.instagram.com/"
        };
        var cookieStr = formatCookieHeader(sessionId);
        if (cookieStr) {
            h["Cookie"] = cookieStr;
            var mCsrf = cookieStr.match(/csrftoken=([^;]+)/);
            if (mCsrf) {
                h["X-CSRFToken"] = mCsrf[1];
            }
        }
        return h;
    }

    function formatDate(ts) {
        if (!ts) return null;
        try {
            var d = new Date(typeof ts === "number" && ts < 10000000000 ? ts * 1000 : ts);
            return d.toISOString();
        } catch (e) {
            return null;
        }
    }

    function extractShortcode(url) {
        if (!url) return null;
        var cleaned = url.trim();
        // 1. Standar: /p/ID, /reel/ID, /reels/ID, /tv/ID, /share/p/ID, /share/reel/ID, /share/ID
        var m = cleaned.match(/(?:\/p\/|\/reel\/|\/reels\/|\/tv\/|\/share\/p\/|\/share\/reel\/|\/share\/)([A-Za-z0-9_-]+)/i);
        if (m) return m[1];
        // 2. Stories: /stories/username/ID atau /stories/highlights/ID
        var mStory = cleaned.match(/\/stories\/(?:highlights\/|[^/]+\/)([0-9A-Za-z_-]+)/i);
        if (mStory) return mStory[1];
        return null;
    }

    function shortcodeToMediaId(shortcode) {
        if (!shortcode) return "";
        var alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var result = [0];
        for (var i = 0; i < shortcode.length; i++) {
            var val = alphabet.indexOf(shortcode[i]);
            if (val === -1) continue;
            var carry = val;
            for (var j = 0; j < result.length; j++) {
                var num = result[j] * 64 + carry;
                result[j] = num % 10;
                carry = Math.floor(num / 10);
            }
            while (carry > 0) {
                result.push(carry % 10);
                carry = Math.floor(carry / 10);
            }
        }
        return result.reverse().join("");
    }

    function parseCount(str) {
        if (!str) return 0;
        var clean = String(str).trim().toUpperCase().replace(/,/g, "");
        try {
            if (clean.indexOf("M") !== -1) return Math.round(parseFloat(clean.replace("M", "")) * 1000000);
            if (clean.indexOf("K") !== -1) return Math.round(parseFloat(clean.replace("K", "")) * 1000);
            return parseInt(clean, 10) || 0;
        } catch(e) {
            return 0;
        }
    }

    function resolveUserId(username, sessionId) {
        if (!username) return null;

        try {
            // 1. Coba via topsearch API (sangat andal, cepat & tidak mudah terkena rate-limit 429)
            var searchUrl = "https://www.instagram.com/web/search/topsearch/?context=blended&query=" + encodeURIComponent(username);
            var sRes = fetch(searchUrl, { headers: createHeaders(sessionId, "https://www.instagram.com/") });
            if (sRes && sRes.status === 200 && sRes.body) {
                var sJson = JSON.parse(sRes.body);
                if (sJson && sJson.users && sJson.users.length > 0) {
                    for (var ui = 0; ui < sJson.users.length; ui++) {
                        var uObj = sJson.users[ui].user;
                        if (uObj && uObj.username && uObj.username.toLowerCase() === username.toLowerCase()) {
                            if (uObj.pk) return String(uObj.pk);
                            if (uObj.id) return String(uObj.id);
                        }
                    }
                }
            }
        } catch (eSearch) {
            log("[JsExtractor] resolveUserId topsearch notice: " + eSearch);
        }

        try {
            // 2. Coba ekstrak PK dari HTML profil publik
            var pageUrl = "https://www.instagram.com/" + encodeURIComponent(username) + "/";
            var headers = {
                "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
                "Accept": "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8",
                "Accept-Language": "en-US,en;q=0.9"
            };
            var cookieHdr = formatCookieHeader(sessionId);
            if (cookieHdr) {
                headers["Cookie"] = cookieHdr;
            }
            var pageRes = fetch(pageUrl, { headers: headers });
            if (pageRes && pageRes.status === 200 && pageRes.body) {
                var html = pageRes.body;
                var m1 = html.match(/"xig_user_by_igid_v2"\s*:\s*\{\s*"pk"\s*:\s*"(\d+)"/i);
                if (m1 && m1[1]) return m1[1];

                var m2 = html.match(/"xig_logged_out_dynamic_dialog_info"\s*:\s*\{[^}]*?"(?:pk|id)"\s*:\s*"(\d+)"/i);
                if (m2 && m2[1]) return m2[1];

                var m3 = html.match(/"(?:target_id|profile_id)"\s*:\s*"(\d+)"/i);
                if (m3 && m3[1]) return m3[1];
            }
        } catch (e2) {
            log("[JsExtractor] resolveUserId public HTML notice: " + e2);
        }

        return null;
    }

    function extractHighlights(userId, sessionId, items, tokens, username) {
        try {
            var hlEdges = [];
            var refUrl = username ? ("https://www.instagram.com/" + username + "/") : "https://www.instagram.com/";

            // 1A. Ambil daftar reels highlight via Relay 2026 PolarisProfileStoryHighlightsTrayContentQuery (doc_id: 26970053832668570)
            try {
                var trayVars = JSON.stringify({ user_id: String(userId) });
                var postHeaders = {
                    "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
                    "x-ig-app-id": "936619743392459",
                    "x-asbd-id": "129477",
                    "X-FB-Friendly-Name": "PolarisProfileStoryHighlightsTrayContentQuery",
                    "Content-Type": "application/x-www-form-urlencoded",
                    "Referer": refUrl
                };
                var cookieStr = formatCookieHeader(sessionId);
                if (cookieStr) {
                    postHeaders["Cookie"] = cookieStr;
                    var mCsrf = cookieStr.match(/csrftoken=([^;]+)/);
                    if (mCsrf) postHeaders["X-CSRFToken"] = mCsrf[1];
                }
                if (tokens && tokens.csrf && !postHeaders["X-CSRFToken"]) postHeaders["X-CSRFToken"] = tokens.csrf;
                if (tokens && tokens.lsd) postHeaders["X-FB-LSD"] = tokens.lsd;

                var postBody = "doc_id=26970053832668570&variables=" + encodeURIComponent(trayVars);
                if (tokens && tokens.fb_dtsg) postBody = "fb_dtsg=" + encodeURIComponent(tokens.fb_dtsg) + "&" + postBody;
                if (tokens && tokens.lsd) postBody += "&lsd=" + encodeURIComponent(tokens.lsd);

                var trayRes = fetch("https://www.instagram.com/graphql/query", {
                    method: "POST",
                    headers: postHeaders,
                    body: postBody
                });
                if (trayRes && trayRes.status === 401 && tokens) tokens.session_invalid = true;
                if (trayRes && trayRes.status === 200 && trayRes.body && trayRes.body.indexOf("{") === 0) {
                    var trayData = JSON.parse(trayRes.body);
                    if (trayData && trayData.data) {
                        if (trayData.data.highlights && trayData.data.highlights.edges) {
                            hlEdges = trayData.data.highlights.edges;
                        } else if (trayData.data.user && trayData.data.user.edge_highlight_reels && trayData.data.user.edge_highlight_reels.edges) {
                            hlEdges = trayData.data.user.edge_highlight_reels.edges;
                        }
                    }
                }
            } catch (tEx) {
                log("[JsExtractor] Relay highlight tray notice: " + tEx);
            }

            // 1B. Fallback: Ambil daftar reels highlight via query_hash resmi Instagram Web
            if (hlEdges.length === 0) {
                try {
                    var gqlVars = JSON.stringify({
                        user_id: userId,
                        include_chaining: false,
                        include_reel: true,
                        include_suggested_users: false,
                        include_logged_out_extras: false,
                        include_highlight_reels: true
                    });
                    var gqlUrl = "https://www.instagram.com/graphql/query/?query_hash=d4d88dc1500312af6f937f7b804c68c3&variables=" + encodeURIComponent(gqlVars);
                    var gqlRes = fetch(gqlUrl, { headers: createHeaders(sessionId, refUrl) });
                    if (gqlRes && gqlRes.status === 401 && tokens) tokens.session_invalid = true;
                    if (gqlRes && gqlRes.status === 200 && gqlRes.body && gqlRes.body.indexOf("{") === 0) {
                        var gqlData = JSON.parse(gqlRes.body);
                        if (gqlData && gqlData.data && gqlData.data.user) {
                            if (gqlData.data.user.edge_highlight_reels) {
                                hlEdges = gqlData.data.user.edge_highlight_reels.edges || [];
                            }
                        }
                    }
                } catch (gEx) {
                    log("[JsExtractor] GraphQL highlight query notice: " + gEx);
                }
            }

            log("[JsExtractor] Found " + hlEdges.length + " highlight reels via GraphQL");

            var hlIds = [];
            var hlReelIds = [];
            var hlTitles = {};
            var hlCovers = {};

            for (var i = 0; i < hlEdges.length; i++) {
                var node = hlEdges[i].node;
                if (!node) continue;
                var rawId = String(node.id || "");
                var cleanId = rawId.indexOf("highlight:") === 0 ? rawId.substring(10) : rawId;
                var fullHlId = rawId.indexOf("highlight:") === 0 ? rawId : ("highlight:" + rawId);
                var hlTitle = node.title || "Highlight";
                hlIds.push(cleanId);
                hlReelIds.push(fullHlId);
                hlTitles[cleanId] = hlTitle;
                hlTitles[fullHlId] = hlTitle;

                var coverUrl = "";
                if (node.cover_media_cropped_thumbnail && node.cover_media_cropped_thumbnail.url) {
                    coverUrl = node.cover_media_cropped_thumbnail.url;
                } else if (node.cover_media && node.cover_media.cropped_image_version && node.cover_media.cropped_image_version.url) {
                    coverUrl = node.cover_media.cropped_image_version.url;
                } else if (node.cover_media && node.cover_media.thumbnail_src) {
                    coverUrl = node.cover_media.thumbnail_src;
                }
                if (coverUrl) {
                    hlCovers[cleanId] = coverUrl;
                    hlCovers[fullHlId] = coverUrl;
                }
            }

            var itemsExtracted = 0;

            function appendHighlightReelItems(reelsMediaArr) {
                if (!reelsMediaArr || !reelsMediaArr.length) return;
                for (var r = 0; r < reelsMediaArr.length; r++) {
                    var reel = reelsMediaArr[r];
                    if (!reel) continue;
                    var rId = String(reel.id || "");
                    var cleanRId = rId.indexOf("highlight:") === 0 ? rId.substring(10) : rId;
                    var rTitle = hlTitles[rId] || hlTitles[cleanRId] || (reel.title || "Highlight");
                    var rItems = reel.items || [];

                    for (var itIdx = 0; itIdx < rItems.length; itIdx++) {
                        var it = rItems[itIdx];
                        if (!it) continue;
                        var isVid = !!it.is_video || (it.media_type === 2) || !!(it.video_versions && it.video_versions.length > 0);
                        var itThumb = it.display_url || "";
                        if (!itThumb && it.image_versions2 && it.image_versions2.candidates && it.image_versions2.candidates.length > 0) {
                            itThumb = it.image_versions2.candidates[0].url;
                        }
                        if (!itThumb && it.display_resources && it.display_resources.length > 0) {
                            itThumb = it.display_resources[it.display_resources.length - 1].src;
                        }
                        var itMedia = itThumb;
                        if (isVid) {
                            if (it.video_versions && it.video_versions.length > 0) {
                                itMedia = it.video_versions[0].url;
                            } else if (it.video_resources && it.video_resources.length > 0) {
                                itMedia = it.video_resources[it.video_resources.length - 1].src;
                            }
                        }

                        var dateStr = formatDate(it.taken_at || it.taken_at_timestamp);
                        var itemTitle = "Highlight - " + rTitle + (dateStr ? " (" + dateStr.substring(0, 10) + ")" : "");
                        var itemId = String(it.pk || it.id || (cleanRId + "_" + itIdx));

                        items.push({
                            id: itemId,
                            shortcode: String(it.code || itemId),
                            title: itemTitle,
                            thumbnail_url: itThumb,
                            media_url: itMedia,
                            category: "Highlight",
                            is_video: isVid,
                            is_carousel: false,
                            carousel_count: 1,
                            carousel_urls: [itMedia],
                            is_selected: false,
                            date: dateStr,
                            album_title: rTitle,
                            album_id: cleanRId
                        });
                        itemsExtracted++;
                    }
                }
            }

            // 2A. Ambil item highlight via Relay 2026 PolarisStoriesV3ReelPageStandaloneQuery (doc_id: 28449850404637481)
            if (hlReelIds.length > 0) {
                var postHeaders = {
                    "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
                    "x-ig-app-id": "936619743392459",
                    "x-asbd-id": "129477",
                    "X-FB-Friendly-Name": "PolarisStoriesV3ReelPageStandaloneQuery",
                    "Content-Type": "application/x-www-form-urlencoded",
                    "Referer": refUrl
                };
                var cookieStr2 = formatCookieHeader(sessionId);
                if (cookieStr2) {
                    postHeaders["Cookie"] = cookieStr2;
                    var mCsrf2 = cookieStr2.match(/csrftoken=([^;]+)/);
                    if (mCsrf2) postHeaders["X-CSRFToken"] = mCsrf2[1];
                }
                if (tokens && tokens.csrf && !postHeaders["X-CSRFToken"]) postHeaders["X-CSRFToken"] = tokens.csrf;
                if (tokens && tokens.lsd) postHeaders["X-FB-LSD"] = tokens.lsd;

                function fetchReelBatch(ids) {
                    try {
                        var stVars = JSON.stringify({
                            is_highlight: true,
                            media_id: null,
                            reel_ids_arr: ids,
                            __relay_internal__pv__PolarisCommunityNoteStoriesLabelEnabledrelayprovider: false
                        });
                        var stBody = "doc_id=28449850404637481&variables=" + encodeURIComponent(stVars);
                        if (tokens && tokens.fb_dtsg) stBody = "fb_dtsg=" + encodeURIComponent(tokens.fb_dtsg) + "&" + stBody;
                        if (tokens && tokens.lsd) stBody += "&lsd=" + encodeURIComponent(tokens.lsd);

                        var stRes = fetch("https://www.instagram.com/graphql/query", {
                            method: "POST",
                            headers: postHeaders,
                            body: stBody
                        });
                        if (stRes && stRes.status === 200 && stRes.body && stRes.body.indexOf("{") === 0) {
                            var stData = JSON.parse(stRes.body);
                            var rmConn = stData && stData.data ? stData.data.xdt_api__v1__feed__reels_media : null;
                            var rmList = rmConn && rmConn.reels_media ? rmConn.reels_media : [];
                            if (rmList.length > 0) {
                                appendHighlightReelItems(rmList);
                                return true;
                            }
                        }
                    } catch (stEx) {
                        log("[JsExtractor] Relay highlight standalone items notice: " + stEx);
                    }
                    return false;
                }

                // Batch per 3 reels agar tidak memicu HTTP 500 Meta
                for (var hb = 0; hb < hlReelIds.length; hb += 3) {
                    var hBatch = hlReelIds.slice(hb, hb + 3);
                    var hOk = fetchReelBatch(hBatch);
                    if (!hOk) {
                        // Retry individual reels in this batch
                        for (var hi = 0; hi < hBatch.length; hi++) {
                            fetchReelBatch([hBatch[hi]]);
                        }
                    }
                }
            }

            // 2B. Fallback: Ambil seluruh foto dan video riil di dalam masing-masing highlight reel via GraphQL batch query
            if (itemsExtracted === 0 && hlIds.length > 0) {
                try {
                    var batchVars = JSON.stringify({
                        reel_ids: [],
                        tag_names: [],
                        location_ids: [],
                        highlight_reel_ids: hlIds,
                        precomposed_overlay: false
                    });
                    var batchUrl = "https://www.instagram.com/graphql/query/?query_hash=303a4ae99711322310f25250d988f3b7&variables=" + encodeURIComponent(batchVars);
                    var batchRes = fetch(batchUrl, { headers: createHeaders(sessionId, refUrl) });

                    if (batchRes && batchRes.status === 200 && batchRes.body && batchRes.body.indexOf("{") === 0) {
                        var bData = JSON.parse(batchRes.body);
                        var reelsMedia = (bData && bData.data && bData.data.reels_media) ? bData.data.reels_media : [];
                        appendHighlightReelItems(reelsMedia);
                    }
                } catch (bEx) {
                    log("[JsExtractor] GraphQL highlight batch items notice: " + bEx);
                }
            }

            log("[JsExtractor] Extracted " + itemsExtracted + " highlight media items across " + hlEdges.length + " reels");

            // 3. Fallback: Jika batch query tidak menghasilkan item, simpan cover album
            if (itemsExtracted === 0) {
                for (var j = 0; j < hlIds.length; j++) {
                    var hid = hlIds[j];
                    var htitle = hlTitles[hid] || "Highlight";
                    var hcover = hlCovers[hid];
                    if (hcover) {
                        items.push({
                            id: hid,
                            shortcode: hid,
                            title: "Highlight - " + htitle,
                            thumbnail_url: hcover,
                            media_url: hcover,
                            category: "Highlight",
                            is_video: false,
                            is_carousel: false,
                            carousel_count: 1,
                            carousel_urls: [hcover],
                            is_selected: false,
                            date: null,
                            album_title: htitle,
                            album_id: hid
                        });
                    }
                }
            }
        } catch (e) {
            log("[JsExtractor] extractHighlights error: " + e);
        }
    }

    function extractReels(userId, sessionId, maxPosts, items, seenIds) {
        if (!userId || !sessionId || sessionId.trim().length <= 5) return;
        log("[JsExtractor] extractReels started for user ID: " + userId);
        try {
            var targetMax = maxPosts || 100;
            var headers = createHeaders(sessionId, "https://www.instagram.com/");
            var docId = "7845543455542541";
            var pageCursor = null;
            var hasNext = true;
            var pageCount = 0;

            while (hasNext && pageCount < 10) {
                pageCount++;
                var vars = {
                    "data": {
                        "page_size": 50,
                        "include_feed_video": true,
                        "target_user_id": String(userId)
                    }
                };
                if (pageCursor) {
                    vars.data.max_id = pageCursor;
                }

                var url = "https://www.instagram.com/graphql/query/?doc_id=" + docId + "&variables=" + encodeURIComponent(JSON.stringify(vars));
                var res = fetch(url, { headers: headers });
                if (!res || res.status !== 200 || !res.body) {
                    log("[JsExtractor] extractReels doc_id status: " + (res ? res.status : "null"));
                    break;
                }

                var raw = res.body;
                if (raw.indexOf("for (;;);") === 0) raw = raw.substring(9);
                if (raw.indexOf("<") === 0) break;

                var data = null;
                try {
                    data = JSON.parse(raw);
                } catch (e) {
                    log("[JsExtractor] extractReels parse err: " + e);
                    break;
                }

                var conn = data && data.data ? data.data.xdt_api__v1__clips__user__connection_v2 : null;
                if (!conn || !conn.edges || conn.edges.length === 0) {
                    log("[JsExtractor] extractReels no edges returned");
                    break;
                }

                var edges = conn.edges;
                var addedReels = 0;
                for (var i = 0; i < edges.length; i++) {
                    var node = edges[i].node;
                    var media = (node && node.media) ? node.media : node;
                    if (!media) continue;

                    var pk = String(media.pk || media.id || ("reel_" + (items.length + 1)));
                    var code = String(media.code || pk);

                    // Jika reel sudah ada di feed utama, update kategori & media URL video agar pasti Reels
                    if (seenIds[pk] || seenIds[code]) {
                        for (var ex = 0; ex < items.length; ex++) {
                            if (items[ex].id === pk || items[ex].shortcode === code) {
                                items[ex].category = "Reels";
                                items[ex].is_video = true;
                                if (media.video_versions && media.video_versions.length > 0 && !items[ex].media_url) {
                                    items[ex].media_url = media.video_versions[0].url;
                                }
                                break;
                            }
                        }
                        continue;
                    }

                    seenIds[pk] = true;
                    seenIds[code] = true;

                    var thumb = "";
                    if (media.image_versions2 && media.image_versions2.candidates && media.image_versions2.candidates.length > 0) {
                        thumb = media.image_versions2.candidates[0].url;
                    }

                    var videoUrl = thumb;
                    if (media.video_versions && media.video_versions.length > 0) {
                        videoUrl = media.video_versions[0].url;
                    }

                    var cap = "";
                    if (media.caption && media.caption.text) {
                        cap = media.caption.text;
                    }
                    var playCount = media.play_count || media.view_count || 0;
                    var playStr = "";
                    if (playCount >= 1000000) {
                        playStr = " (" + (Math.round(playCount / 100000) / 10) + "M tayangan)";
                    } else if (playCount >= 1000) {
                        playStr = " (" + Math.round(playCount / 1000) + "K tayangan)";
                    } else if (playCount > 0) {
                        playStr = " (" + playCount + " tayangan)";
                    }

                    var title = cap ? cap.split("\n")[0].substring(0, 80) : ("Reel " + code + playStr);

                    items.push({
                        id: pk,
                        shortcode: code,
                        title: title,
                        thumbnail_url: thumb,
                        media_url: videoUrl,
                        category: "Reels",
                        is_video: true,
                        is_carousel: false,
                        carousel_count: 1,
                        carousel_urls: [videoUrl],
                        is_selected: false,
                        date: formatDate(media.taken_at)
                    });
                    addedReels++;
                }

                log("[JsExtractor] extractReels page " + pageCount + " added " + addedReels + " reels");

                var pageInfo = conn.page_info || {};
                pageCursor = pageInfo.end_cursor || pageInfo.max_id || null;
                hasNext = !!pageInfo.has_next_page;
                if (!pageCursor || addedReels === 0) break;
            }
        } catch (rEx) {
            log("[JsExtractor] extractReels exception: " + rEx);
        }
    }

    function extractStories(userId, sessionId, items, tokens, username) {
        try {
            var storyCount = 0;
            var refUrl = username ? ("https://www.instagram.com/" + username + "/") : "https://www.instagram.com/";

            function appendStoryReelItems(reelsMediaArr) {
                if (!reelsMediaArr || !reelsMediaArr.length) return;
                for (var r = 0; r < reelsMediaArr.length; r++) {
                    var reel = reelsMediaArr[r];
                    if (!reel) continue;
                    var rItems = reel.items || [];
                    log("[JsExtractor] Found " + rItems.length + " active stories in reel");
                    for (var i = 0; i < rItems.length; i++) {
                        var item = rItems[i];
                        if (!item) continue;
                        var isVid = !!item.is_video || (item.media_type === 2) || !!(item.video_versions && item.video_versions.length > 0);
                        var thumbUrl = item.display_url || "";
                        if (!thumbUrl && item.image_versions2 && item.image_versions2.candidates && item.image_versions2.candidates.length > 0) {
                            thumbUrl = item.image_versions2.candidates[0].url;
                        }
                        if (!thumbUrl && item.display_resources && item.display_resources.length > 0) {
                            thumbUrl = item.display_resources[item.display_resources.length - 1].src;
                        }
                        var mediaUrl = thumbUrl;
                        if (isVid) {
                            if (item.video_versions && item.video_versions.length > 0) {
                                mediaUrl = item.video_versions[0].url;
                            } else if (item.video_resources && item.video_resources.length > 0) {
                                mediaUrl = item.video_resources[item.video_resources.length - 1].src;
                            }
                        }

                        var dateStr = formatDate(item.taken_at || item.taken_at_timestamp);
                        var stId = String(item.pk || item.id || ("story_" + i));
                        items.push({
                            id: stId,
                            shortcode: String(item.code || stId),
                            title: "Story " + (dateStr ? "(" + dateStr.substring(0, 10) + ")" : ""),
                            thumbnail_url: thumbUrl,
                            media_url: mediaUrl,
                            category: "Story",
                            is_video: isVid,
                            is_carousel: false,
                            carousel_count: 1,
                            carousel_urls: [mediaUrl],
                            is_selected: false,
                            date: dateStr
                        });
                        storyCount++;
                    }
                }
            }

            // 1A. Ambil stories via Relay 2026 PolarisStoriesV3ReelPageStandaloneQuery (doc_id: 28449850404637481)
            try {
                var stVars = JSON.stringify({
                    is_highlight: false,
                    media_id: null,
                    reel_ids_arr: [String(userId)],
                    __relay_internal__pv__PolarisCommunityNoteStoriesLabelEnabledrelayprovider: false
                });
                var stHeaders = {
                    "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
                    "x-ig-app-id": "936619743392459",
                    "x-asbd-id": "129477",
                    "X-FB-Friendly-Name": "PolarisStoriesV3ReelPageStandaloneQuery",
                    "Content-Type": "application/x-www-form-urlencoded",
                    "Referer": refUrl
                };
                var cookieStr = formatCookieHeader(sessionId);
                if (cookieStr) {
                    stHeaders["Cookie"] = cookieStr;
                    var mCsrf = cookieStr.match(/csrftoken=([^;]+)/);
                    if (mCsrf) stHeaders["X-CSRFToken"] = mCsrf[1];
                }
                if (tokens && tokens.csrf && !stHeaders["X-CSRFToken"]) stHeaders["X-CSRFToken"] = tokens.csrf;
                if (tokens && tokens.lsd) stHeaders["X-FB-LSD"] = tokens.lsd;

                var stBody = "doc_id=28449850404637481&variables=" + encodeURIComponent(stVars);
                if (tokens && tokens.fb_dtsg) stBody = "fb_dtsg=" + encodeURIComponent(tokens.fb_dtsg) + "&" + stBody;
                if (tokens && tokens.lsd) stBody += "&lsd=" + encodeURIComponent(tokens.lsd);

                var stRes = fetch("https://www.instagram.com/graphql/query", {
                    method: "POST",
                    headers: stHeaders,
                    body: stBody
                });
                if (stRes && stRes.status === 401 && tokens) tokens.session_invalid = true;
                if (stRes && stRes.status === 200 && stRes.body && stRes.body.indexOf("{") === 0) {
                    var stData = JSON.parse(stRes.body);
                    var rmConn = stData && stData.data ? stData.data.xdt_api__v1__feed__reels_media : null;
                    var rmList = rmConn && rmConn.reels_media ? rmConn.reels_media : [];
                    appendStoryReelItems(rmList);
                }
            } catch (rStEx) {
                log("[JsExtractor] Relay story standalone notice: " + rStEx);
            }

            // 1B. Fallback: Ambil stories via GraphQL query hash resmi Instagram Web (query_hash: 303a4ae99711322310f25250d988f3b7)
            if (storyCount === 0) {
                var gqlVars = JSON.stringify({
                    reel_ids: [String(userId)],
                    tag_names: [],
                    location_ids: [],
                    highlight_reel_ids: [],
                    precomposed_overlay: false
                });
                var gqlUrl = "https://www.instagram.com/graphql/query/?query_hash=303a4ae99711322310f25250d988f3b7&variables=" + encodeURIComponent(gqlVars);
                var gqlRes = fetch(gqlUrl, { headers: createHeaders(sessionId, refUrl) });
                if (gqlRes && gqlRes.status === 401 && tokens) tokens.session_invalid = true;

                if (gqlRes && gqlRes.status === 200 && gqlRes.body && gqlRes.body.indexOf("{") === 0) {
                    try {
                        var gqlData = JSON.parse(gqlRes.body);
                        var reelsMedia = (gqlData && gqlData.data && gqlData.data.reels_media) ? gqlData.data.reels_media : [];
                        appendStoryReelItems(reelsMedia);
                    } catch (pEx) {
                        log("[JsExtractor] GraphQL story parse notice: " + pEx);
                    }
                }
            }

            // 2. Fallback jika GraphQL tidak mengembalikan data
            if (storyCount === 0) {
                var reelUrl = "https://www.instagram.com/api/v1/feed/reels_media/?reel_ids=" + encodeURIComponent(userId);
                var reelRes = fetch(reelUrl, { headers: createHeaders(sessionId, refUrl) });
                if (reelRes && reelRes.status === 401 && tokens) tokens.session_invalid = true;
                if (reelRes && reelRes.status === 200 && reelRes.body && reelRes.body.indexOf("{") === 0) {
                    var reelData = JSON.parse(reelRes.body);
                    var reelsMap = reelData.reels || {};
                    var userReel = reelsMap[userId];
                    if (userReel && userReel.items) {
                        appendStoryReelItems([userReel]);
                    } else if (reelData.reels_media && reelData.reels_media.length > 0) {
                        appendStoryReelItems(reelData.reels_media);
                    }
                }
            }
        } catch (e) {
            log("[JsExtractor] extractStories error: " + e);
        }
    }

    function parseNodeToItem(node, defaultIndex) {
        if (!node) return null;
        try {
            var pk = String(node.pk || node.id || ("post_" + defaultIndex));
            var shortcode = String(node.code || node.shortcode || pk);
            var cap = "";
            if (node.caption && node.caption.text) {
                cap = node.caption.text;
            } else if (node.edge_media_to_caption && node.edge_media_to_caption.edges && node.edge_media_to_caption.edges.length > 0) {
                cap = node.edge_media_to_caption.edges[0].node.text || "";
            }
            var title = cap ? cap.split("\n")[0].substring(0, 80) : ("Post " + defaultIndex);

            var cMedia = node.carousel_media || [];
            var isCar = (cMedia.length > 1) || (node.media_type === 8) || (node.__typename === "GraphSidecar");
            var ptype = node.product_type || "";
            var mtype = node.media_type || (node.is_video ? 2 : 1);
            var isVid = (ptype === "clips" || mtype === 2 || !!node.is_video);
            var cat = isVid ? "Reels" : "Foto";

            var thumb = "";
            if (node.image_versions2 && node.image_versions2.candidates && node.image_versions2.candidates.length > 0) {
                thumb = node.image_versions2.candidates[0].url;
            } else if (node.display_url) {
                thumb = node.display_url;
            }

            var carouselUrls = [];
            if (isCar && cMedia.length > 0) {
                for (var c = 0; c < cMedia.length; c++) {
                    var slide = cMedia[c];
                    if (slide.image_versions2 && slide.image_versions2.candidates && slide.image_versions2.candidates.length > 0) {
                        carouselUrls.push(slide.image_versions2.candidates[0].url);
                    } else if (slide.display_url) {
                        carouselUrls.push(slide.display_url);
                    }
                }
            } else if (isCar && node.edge_sidecar_to_children && node.edge_sidecar_to_children.edges) {
                var chEdges = node.edge_sidecar_to_children.edges;
                for (var c2 = 0; c2 < chEdges.length; c2++) {
                    var chNode = chEdges[c2].node;
                    if (chNode) {
                        var chMedia = (chNode.is_video && chNode.video_url) ? chNode.video_url : chNode.display_url;
                        if (chMedia) carouselUrls.push(chMedia);
                    }
                }
            }
            if (carouselUrls.length === 0 && thumb) {
                carouselUrls.push(thumb);
            }

            var mediaUrl = thumb;
            if (isVid && node.video_versions && node.video_versions.length > 0) {
                mediaUrl = node.video_versions[0].url;
            } else if (isVid && node.video_url) {
                mediaUrl = node.video_url;
            } else if (carouselUrls.length > 0) {
                mediaUrl = carouselUrls[0];
            }

            return {
                id: pk,
                shortcode: shortcode,
                title: title,
                thumbnail_url: thumb,
                media_url: mediaUrl,
                category: cat,
                is_video: isVid,
                is_carousel: isCar,
                carousel_count: carouselUrls.length,
                carousel_urls: carouselUrls,
                is_selected: false,
                date: formatDate(node.taken_at || node.taken_at_timestamp)
            };
        } catch (pNodeEx) {
            log("[JsExtractor] parseNodeToItem error: " + pNodeEx);
            return null;
        }
    }

    function extractTimelineFeed(userData, maxPosts, items, tokens, seenIds) {
        try {
            var timeline = userData.edge_owner_to_timeline_media;
            if (!timeline || !timeline.edges) return;
            var edges = timeline.edges;
            var limit = Math.min(edges.length, maxPosts || 100);

            for (var i = 0; i < limit; i++) {
                var node = edges[i].node;
                if (!node) continue;
                var it = parseNodeToItem(node, items.length + 1);
                if (it && !seenIds[it.id]) {
                    seenIds[it.id] = true;
                    items.push(it);
                }
            }

            if (timeline.page_info) {
                tokens.end_cursor = timeline.page_info.end_cursor;
                tokens.has_next_page = timeline.page_info.has_next_page;
            }
        } catch (e) {
            log("[JsExtractor] extractTimelineFeed error: " + e);
        }
    }

    function extractTimelineFromPublicHtml(username, sessionId, maxPosts, items, profileData, tokens, seenIds) {
        function parseHtml(html, resHeaders) {
            if (!html) return;
            log("[JsExtractor] parseHtml check: shortcode=" + (html.indexOf("shortcode") !== -1) + ", edge_owner=" + (html.indexOf("edge_owner_to_timeline_media") !== -1) + ", xdt_api=" + (html.indexOf("xdt_api") !== -1) + ", items=" + (html.indexOf('"items"') !== -1));

            var scMatches = html.match(/"shortcode"\s*:\s*"([^"]+)"/g);
            log("[JsExtractor] Total shortcode matches in HTML: " + (scMatches ? scMatches.length : 0) + (scMatches ? " (" + scMatches.join(", ") + ")" : ""));

            var scriptRegexAll = /<script([^>]*)>([\s\S]*?)<\/script>/gi;
            var scM;
            var sNum = 0;
            while ((scM = scriptRegexAll.exec(html)) !== null) {
                sNum++;
                var sAttrs = scM[1];
                var sBody = scM[2];
                if (sBody.indexOf("shortcode") !== -1) {
                    log("[JsExtractor] Script #" + sNum + " (attrs: " + sAttrs.substring(0, 60) + ") has 'shortcode'! Length: " + sBody.length + ", snippet: " + sBody.substring(0, 250));
                    // Cek pola apa saja yang ada di dalam script ini
                    var hasTimeline = sBody.indexOf("timeline") !== -1;
                    var hasFeed = sBody.indexOf("feed") !== -1;
                    var hasEdges = sBody.indexOf("edges") !== -1;
                    var hasItems = sBody.indexOf('"items"') !== -1;
                    var hasMedia = sBody.indexOf("media") !== -1;
                    log("[JsExtractor] Script #" + sNum + " keywords: timeline=" + hasTimeline + ", feed=" + hasFeed + ", edges=" + hasEdges + ", items=" + hasItems + ", media=" + hasMedia);
                    
                    // Cari kata kunci di sekitar kata 'shortcode'
                    var scPos = sBody.indexOf("shortcode");
                    while (scPos !== -1) {
                        var snippet = sBody.substring(Math.max(0, scPos - 100), Math.min(sBody.length, scPos + 150));
                        log("[JsExtractor] Script #" + sNum + " shortcode context: " + snippet);
                        scPos = sBody.indexOf("shortcode", scPos + 1);
                    }
                }
            }
            var mImg = html.match(/property="og:image"\s+content="([^"]+)"/) || html.match(/content="([^"]+)"\s+property="og:image"/);
            if (mImg && (!profileData.profile_pic_url || profileData.profile_pic_url.length === 0)) {
                profileData.profile_pic_url = unescapeHtmlEntities(mImg[1]);
            }

            var mTitle = html.match(/property="og:title"\s+content="([^"]+)"/) || html.match(/content="([^"]+)"\s+property="og:title"/);
            if (mTitle) {
                var ogTitle = unescapeHtmlEntities(mTitle[1]);
                var mFn = ogTitle.match(/^(.*?)\s*\(@/);
                if (mFn && mFn[1].trim()) profileData.full_name = mFn[1].trim();
            }

            var mDesc = html.match(/property="og:description"\s+content="([^"]+)"/) || html.match(/content="([^"]+)"\s+property="og:description"/);
            if (mDesc) {
                var descText = unescapeHtmlEntities(mDesc[1]);
                var mStats = descText.match(/([0-9.,KMBkmb]+)\s+Followers,\s+([0-9.,KMBkmb]+)\s+Following,\s+([0-9.,KMBkmb]+)\s+Posts/i);
                if (mStats) {
                    profileData.followers_count = parseCount(mStats[1]);
                    profileData.following_count = parseCount(mStats[2]);
                    profileData.posts_count = parseCount(mStats[3]);
                }
            }

            var mPkHtml = html.match(/"xig_user_by_igid_v2"\s*:\s*\{\s*"pk"\s*:\s*"(\d+)"/i) || html.match(/"xig_logged_out_dynamic_dialog_info"\s*:\s*\{[^}]*?"(?:pk|id)"\s*:\s*"(\d+)"/i) || html.match(/"(?:target_id|profile_id)"\s*:\s*"(\d+)"/i);
            if (mPkHtml && mPkHtml[1]) {
                profileData.user_id = mPkHtml[1];
                tokens.user_id = mPkHtml[1];
            }

            // Ekstrak token keamanan untuk GraphQL
            var mLsd = html.match(/"LSD",\[\],\{"token":"([^"]+)"/) || html.match(/"lsd":"([^"]+)"/);
            if (mLsd && !tokens.lsd) tokens.lsd = mLsd[1];

            var mDtsg = html.match(/"dtsg":\{"token":"([^"]+)"/) || html.match(/"DTSGInitialData",\[\],\{"token":"([^"]+)"/);
            if (mDtsg && !tokens.fb_dtsg) tokens.fb_dtsg = mDtsg[1];

            if (resHeaders) {
                var setCookie = resHeaders["Set-Cookie"] || resHeaders["set-cookie"] || "";
                var mCsrf = setCookie.match(/csrftoken=([^;]+)/);
                if (mCsrf && !tokens.csrf) tokens.csrf = mCsrf[1];
            }
            if (!tokens.csrf && sessionId) {
                var mCsrfCookie = String(sessionId).match(/csrftoken=([^;]+)/);
                if (mCsrfCookie) tokens.csrf = mCsrfCookie[1];
            }

            var scriptRegex = /<script type="application\/json"[^>]*>([\s\S]*?)<\/script>/gi;
            var match;
            var scriptIdx = 0;
            while ((match = scriptRegex.exec(html)) !== null) {
                scriptIdx++;
                var scriptContent = match[1];
                if (scriptIdx === 12) {
                    var sShort = scriptContent.match(/"shortcode"\s*:\s*"([^"]+)"/g);
                    var sDisplay = scriptContent.match(/"display_url"\s*:\s*"([^"]+)"/g);
                    var sEdges = scriptContent.match(/"edges"\s*:\s*\[/g);
                    log("[JsExtractor] Script #12 stats: shortcodes: " + (sShort ? sShort.length : 0) + ", display_urls: " + (sDisplay ? sDisplay.length : 0) + ", edges: " + (sEdges ? sEdges.length : 0));
                    if (sShort) {
                        log("[JsExtractor] Script #12 shortcodes: " + sShort.slice(0, 5).join(", "));
                    }
                }
                if (scriptContent.indexOf("polaris_timeline_connection") !== -1 ||
                    scriptContent.indexOf("edge_owner_to_timeline_media") !== -1 ||
                    scriptContent.indexOf("xdt_api__v1__feed__user_timeline_graphql_connection") !== -1) {
                    try {
                        var parsed = JSON.parse(scriptContent);
                        function findConn(obj) {
                            if (!obj || typeof obj !== "object") return null;
                            if (obj.polaris_timeline_connection) return obj.polaris_timeline_connection;
                            if (obj.edge_owner_to_timeline_media) return obj.edge_owner_to_timeline_media;
                            if (obj.xdt_api__v1__feed__user_timeline_graphql_connection) return obj.xdt_api__v1__feed__user_timeline_graphql_connection;
                            if (obj.user && obj.user.edge_owner_to_timeline_media) return obj.user.edge_owner_to_timeline_media;
                            if (obj.timeline) return obj.timeline;
                            if (Array.isArray(obj)) {
                                for (var i = 0; i < obj.length; i++) {
                                    var r = findConn(obj[i]);
                                    if (r) return r;
                                }
                            } else {
                                for (var k in obj) {
                                    if (Object.prototype.hasOwnProperty.call(obj, k)) {
                                        var r2 = findConn(obj[k]);
                                        if (r2) return r2;
                                    }
                                }
                            }
                            return null;
                        }

                        var conn = findConn(parsed);
                        if (conn && conn.edges && conn.edges.length > 0) {
                            var limit = Math.min(conn.edges.length, maxPosts || 100);
                            for (var j = 0; j < limit; j++) {
                                var edge = conn.edges[j];
                                if (!edge || !edge.node) continue;
                                var it = parseNodeToItem(edge.node, items.length + 1);
                                if (it && !seenIds[it.id]) {
                                    seenIds[it.id] = true;
                                    items.push(it);
                                }
                            }

                            if (conn.page_info) {
                                tokens.end_cursor = conn.page_info.end_cursor;
                                if (items.length > 0) {
                                    tokens.has_next_page = conn.page_info.has_next_page;
                                }
                            }
                            log("[JsExtractor] Extracted " + items.length + " feed items via HTML script data (has_next: " + !!tokens.has_next_page + ")");
                            break;
                        }
                    } catch (sEx) { }
                }
            }

            // Fallback ke tag <img>
            if (items.length === 0) {
                var imgRegex = /<img([^>]+)>/gi;
                var imgMatch;
                var imgIdx = 1;
                var totalImgs = 0;
                while ((imgMatch = imgRegex.exec(html)) !== null) {
                    totalImgs++;
                    var attrs = imgMatch[1];
                    var srcM = attrs.match(/src="([^"]+)"/i);
                    var altM = attrs.match(/alt="([^"]*)"/i);
                    log("[JsExtractor] img #" + totalImgs + ": " + (srcM ? srcM[1].substring(0, 80) : "no-src") + " alt: " + (altM ? altM[1] : "no-alt"));
                    if (srcM && (srcM[1].indexOf("t51.82787-15") !== -1 || srcM[1].indexOf("fbcdn.net") !== -1 || srcM[1].indexOf("cdninstagram.com") !== -1)) {
                        var src = srcM[1].replace(/&amp;/g, "&");
                        if (src.indexOf("s150x150") !== -1 || src === profileData.profile_pic_url) continue;

                        var alt = altM ? altM[1].replace(/&amp;/g, "&").trim() : "";
                        var title = alt ? alt.split("\n")[0].substring(0, 80) : ("Foto " + imgIdx);

                        var idM = src.match(/\/([0-9]{6,}_[0-9]{6,})/);
                        var itemId = idM ? idM[1] : ("post_" + imgIdx);

                        if (!seenIds[itemId]) {
                            seenIds[itemId] = true;
                            items.push({
                                id: itemId,
                                shortcode: itemId,
                                title: title,
                                thumbnail_url: src,
                                media_url: src,
                                category: "Foto",
                                is_video: false,
                                is_carousel: false,
                                carousel_count: 1,
                                carousel_urls: [src],
                                is_selected: false,
                                date: null
                            });
                        }
                        imgIdx++;
                    }
                }
                if (items.length > 0) {
                    log("[JsExtractor] Extracted " + items.length + " feed items via HTML <img> fallback");
                }
            }
        }

        try {
            var url = "https://www.instagram.com/" + username + "/";
            // 1. Coba request dengan session cookie menggunakan header navigasi HTML standar (tanpa X-Requested-With / x-ig-app-id)
            if (sessionId && sessionId.trim().length > 5) {
                try {
                    var navHeaders = {
                        "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
                        "Accept": "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8",
                        "Accept-Language": "en-US,en;q=0.9"
                    };
                    var cookieHdr = formatCookieHeader(sessionId);
                    if (cookieHdr) navHeaders["Cookie"] = cookieHdr;

                    var sRes = fetch(url, { headers: navHeaders });
                    if (sRes && sRes.status === 401 && tokens) {
                        tokens.session_invalid = true;
                        log("[JsExtractor] Session HTML fetch redirected to challenge/login/suspended (status 401)");
                    } else if (sRes && sRes.status === 200 && sRes.body) {
                        log("[JsExtractor] Attempting HTML extraction with user session cookie (HTML length: " + sRes.body.length + ")");
                        parseHtml(sRes.body, sRes.headers);
                    }
                } catch (sEx) {
                    log("[JsExtractor] Session HTML fetch notice: " + sEx);
                }
            }

            // 2. Jika belum dapat user_id / statistik (misal sesi belum ada), fallback ke Googlebot crawler
            if (items.length === 0 && !profileData.user_id && profileData.posts_count === 0) {
                var gHeaders = {
                    "User-Agent": "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)",
                    "Accept": "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8"
                };
                var gRes = fetch(url, { headers: gHeaders });
                if (gRes && gRes.status === 200 && gRes.body) {
                    log("[JsExtractor] Attempting HTML extraction with Googlebot (HTML length: " + gRes.body.length + ")");
                    parseHtml(gRes.body, gRes.headers);
                }
            }
        } catch (hEx) {
            log("[JsExtractor] Public HTML fallback notice: " + hEx);
        }
    }

    function fetchProfileInfoGraphQL(userId, username, sessionId, tokens, profileData) {
        if (!userId || !sessionId || sessionId.trim().length <= 5) return;
        try {
            var vars = {
                "enable_integrity_filters": true,
                "id": String(userId),
                "render_surface": "PROFILE",
                "__relay_internal__pv__PolarisCannesGuardianExperienceEnabledrelayprovider": true,
                "__relay_internal__pv__PolarisCASB976ProfileEnabledrelayprovider": false,
                "__relay_internal__pv__PolarisProfileInformTreatmentBannerEnabledrelayprovider": false,
                "__relay_internal__pv__PolarisWebSchoolsEnabledrelayprovider": false,
                "__relay_internal__pv__PolarisProfileRingsGradientEnabledrelayprovider": false,
                "__relay_internal__pv__PolarisRepostsConsumptionEnabledrelayprovider": false,
                "__relay_internal__pv__PolarisShortDramaEnabledrelayprovider": false
            };

            var postHeaders = {
                "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
                "x-ig-app-id": "936619743392459",
                "x-asbd-id": "129477",
                "X-FB-Friendly-Name": "PolarisProfilePageContentQuery",
                "Content-Type": "application/x-www-form-urlencoded",
                "Referer": "https://www.instagram.com/" + username + "/"
            };

            var cookieStr = formatCookieHeader(sessionId);
            if (cookieStr) {
                postHeaders["Cookie"] = cookieStr;
                var mCsrf = cookieStr.match(/csrftoken=([^;]+)/);
                if (mCsrf) postHeaders["X-CSRFToken"] = mCsrf[1];
            }
            if (tokens && tokens.csrf && !postHeaders["X-CSRFToken"]) {
                postHeaders["X-CSRFToken"] = tokens.csrf;
            }
            if (tokens && tokens.lsd) {
                postHeaders["X-FB-LSD"] = tokens.lsd;
            }

            var postBody = "doc_id=28717443601247930&variables=" + encodeURIComponent(JSON.stringify(vars));
            if (tokens && tokens.fb_dtsg) postBody = "fb_dtsg=" + encodeURIComponent(tokens.fb_dtsg) + "&" + postBody;
            if (tokens && tokens.lsd) postBody += "&lsd=" + encodeURIComponent(tokens.lsd);

            var res = fetch("https://www.instagram.com/graphql/query", {
                method: "POST",
                headers: postHeaders,
                body: postBody
            });

            if (res && res.status === 200 && res.body) {
                var raw = res.body;
                if (raw.indexOf("for (;;);") === 0) raw = raw.substring(9);
                if (raw.indexOf("{") === 0) {
                    var gJson = JSON.parse(raw);
                    var u = gJson && gJson.data ? gJson.data.user : null;
                    if (u) {
                        if (u.username) profileData.username = "@" + u.username;
                        if (u.full_name) profileData.full_name = u.full_name;
                        if (u.biography) profileData.biography = u.biography;
                        var hdPic = (u.hd_profile_pic_url_info && u.hd_profile_pic_url_info.url) ? u.hd_profile_pic_url_info.url : (u.profile_pic_url_hd || u.profile_pic_url || "");
                        if (hdPic) profileData.profile_pic_url = hdPic;
                        if (typeof u.follower_count === "number" && u.follower_count > 0) profileData.followers_count = u.follower_count;
                        if (typeof u.following_count === "number" && u.following_count > 0) profileData.following_count = u.following_count;
                        if (typeof u.media_count === "number" && u.media_count > 0) profileData.posts_count = u.media_count;
                        if (typeof u.is_private === "boolean") profileData.is_private = u.is_private;
                        log("[JsExtractor] PolarisProfilePageContentQuery succeeded for @" + username + " (followers=" + profileData.followers_count + ", posts=" + profileData.posts_count + ")");
                    }
                }
            }
        } catch (e) {
            log("[JsExtractor] fetchProfileInfoGraphQL notice: " + e);
        }
    }

    function paginateTimelineGraphQL(username, sessionId, maxPosts, items, tokens, seenIds, userId, profileData) {
        log("[JsExtractor] paginateTimelineGraphQL started for @" + username + " (userId: " + (userId || "null") + "). Current items: " + items.length + ", maxPosts: " + maxPosts + ", end_cursor: " + (tokens ? tokens.end_cursor : "null") + ", has_next: " + (tokens ? tokens.has_next_page : "null"));
        try {
            if (!sessionId || sessionId.trim().length <= 5) {
                log("[JsExtractor] paginateTimelineGraphQL skipped: no valid sessionId");
                return;
            }
            var endCursor = (tokens && tokens.end_cursor) ? tokens.end_cursor : null;
            // Jika cursor berasal dari SSR HTML Relay (diawali "AQ"), endpoint query internal tidak menerimanya,
            // sehingga kita set null agar query dimulai dari halaman 1 dan merantai cursor internal asli.
            if (endCursor && (endCursor.indexOf("AQ") === 0 || endCursor.indexOf("_") === -1)) {
                endCursor = null;
            }

            var hasNextPage = (tokens ? (tokens.has_next_page !== false) : true);
            if (items.length === 0 || !endCursor) {
                hasNextPage = true;
            }
            var targetMax = maxPosts || 100;
            var pageCount = 0;
            var prevCursor = null;
            var headers = createHeaders(sessionId, "https://www.instagram.com/" + username + "/");

            while (hasNextPage && items.length < targetMax && pageCount < 30) {
                pageCount++;
                var addedThisPage = 0;
                var pageSuccess = false;
                var currentEdgesCount = 0;

                // Gunakan doc_id Relay Instagram 2026 terbaru (PolarisProfilePostsQuery untuk halaman 1, PolarisProfilePostsTabContentQuery_connection untuk halaman berikutnya)
                var docIds = !endCursor
                    ? ["29156678094015645", "28544666141895803", "29658130283778926"]
                    : ["28544666141895803", "29156678094015645", "29658130283778926"];

                // 1. Coba GraphQL POST query via doc_id
                for (var dIdx = 0; dIdx < docIds.length; dIdx++) {
                    var docId = docIds[dIdx];
                    var vars = {
                        "data": {
                            "count": 12,
                            "include_reel_media_seen_timestamp": true,
                            "include_relationship_info": true,
                            "latest_besties_reel_media": true,
                            "latest_reel_media": true
                        },
                        "username": username,
                        "__relay_internal__pv__PolarisMultiCaptionCarouselEnabledrelayprovider": false,
                        "__relay_internal__pv__PolarisShortDramaEnabledrelayprovider": false,
                        "__relay_internal__pv__PolarisSEOIsCrawlerrelayprovider": false,
                        "__relay_internal__pv__PolarisThreadsStyleCommentsEnabledrelayprovider": false,
                        "__relay_internal__pv__PolarisReelsRecoDebugOverlayEnabledrelayprovider": false,
                        "__relay_internal__pv__PolarisIsLoggedInrelayprovider": true,
                        "__relay_internal__pv__PolarisShareSheetV3relayprovider": true
                    };
                    if (endCursor || docId === "28544666141895803") {
                        vars["after"] = endCursor || null;
                        vars["before"] = null;
                        vars["first"] = 12;
                        vars["last"] = null;
                        vars["include_multi_captions"] = false;
                    }

                    var postHeaders = {
                        "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36",
                        "x-ig-app-id": "936619743392459",
                        "x-asbd-id": "129477",
                        "Content-Type": "application/x-www-form-urlencoded",
                        "Referer": "https://www.instagram.com/" + username + "/"
                    };
                    var cookieStr = formatCookieHeader(sessionId);
                    if (cookieStr) {
                        postHeaders["Cookie"] = cookieStr;
                        var mCsrf = cookieStr.match(/csrftoken=([^;]+)/);
                        if (mCsrf) {
                            postHeaders["X-CSRFToken"] = mCsrf[1];
                        }
                    }
                    if (tokens && tokens.csrf && !postHeaders["X-CSRFToken"]) {
                        postHeaders["X-CSRFToken"] = tokens.csrf;
                    }
                    if (tokens && tokens.lsd) {
                        postHeaders["X-FB-LSD"] = tokens.lsd;
                    }
                    if (docId === "29156678094015645" || docId === "29658130283778926") {
                        postHeaders["X-FB-Friendly-Name"] = "PolarisProfilePostsQuery";
                    } else if (docId === "28544666141895803") {
                        postHeaders["X-FB-Friendly-Name"] = "PolarisProfilePostsTabContentQuery_connection";
                    }

                    // Kirim via POST terlebih dahulu (standar Relay Instagram 2026)
                    var postBody = "doc_id=" + docId + "&variables=" + encodeURIComponent(JSON.stringify(vars));
                    if (tokens && tokens.fb_dtsg) postBody = "fb_dtsg=" + encodeURIComponent(tokens.fb_dtsg) + "&" + postBody;
                    if (tokens && tokens.lsd) postBody += "&lsd=" + encodeURIComponent(tokens.lsd);

                    var res = fetch("https://www.instagram.com/graphql/query", {
                        method: "POST",
                        headers: postHeaders,
                        body: postBody
                    });
                    log("[JsExtractor] GraphQL feed doc_id " + docId + " POST status: " + (res ? res.status : "null") + ", body: " + (res && res.body ? res.body.substring(0, 100) : "empty"));

                    if (!res || res.status !== 200 || !res.body) {
                        continue;
                    }

                    var raw = res.body;
                    if (raw.indexOf("for (;;);") === 0) {
                        raw = raw.substring(9);
                    }
                    if (raw.indexOf("<") === 0) {
                        log("[JsExtractor] GraphQL feed doc_id " + docId + " returned HTML, skipping");
                        continue;
                    }

                    var gJson = null;
                    try {
                        gJson = JSON.parse(raw);
                    } catch (pEx) {
                        log("[JsExtractor] GraphQL feed parse error doc_id " + docId + ": " + pEx);
                        continue;
                    }

                    if (gJson && gJson.errors && gJson.errors.length > 0 && !gJson.data) {
                        log("[JsExtractor] GraphQL feed doc_id " + docId + " returned errors");
                        continue;
                    }

                    var conn = null;
                    if (gJson && gJson.data) {
                        conn = gJson.data.xdt_api__v1__feed__user_timeline_graphql_connection ||
                               (gJson.data.user ? (gJson.data.user.edge_owner_to_timeline_media || gJson.data.user.timeline) : null);
                    }

                    if (!conn || !conn.edges) {
                        log("[JsExtractor] GraphQL feed doc_id " + docId + " had no connection or edges. raw: " + JSON.stringify(gJson).substring(0, 300));
                        continue;
                    }

                    var edges = conn.edges;
                    currentEdgesCount = edges.length;
                    for (var e = 0; e < edges.length; e++) {
                        if (items.length >= targetMax) break;
                        var edge = edges[e];
                        if (!edge || !edge.node) continue;

                        // Ekstrak metadata user dari node postingan pertama jika belum lengkap
                        if (edge.node.user) {
                            var nu = edge.node.user;
                            var nuId = nu.pk || nu.id;
                            if (nuId && tokens && !tokens.user_id) {
                                tokens.user_id = String(nuId);
                            }
                            if (profileData) {
                                if (nuId && !profileData.user_id) profileData.user_id = String(nuId);
                                if (nu.full_name && (!profileData.full_name || profileData.full_name === username)) {
                                    profileData.full_name = nu.full_name;
                                }
                                var hdAvatar = (nu.hd_profile_pic_url_info && nu.hd_profile_pic_url_info.url) ? nu.hd_profile_pic_url_info.url : (nu.profile_pic_url || "");
                                if (hdAvatar && !profileData.profile_pic_url) {
                                    profileData.profile_pic_url = hdAvatar;
                                }
                                if (typeof nu.is_private === "boolean") {
                                    profileData.is_private = nu.is_private;
                                }
                            }
                        }

                        var it = parseNodeToItem(edge.node, items.length + 1);
                        if (it) {
                            if (!seenIds[it.id]) {
                                seenIds[it.id] = true;
                                items.push(it);
                                addedThisPage++;
                            } else {
                                for (var exIdx = 0; exIdx < items.length; exIdx++) {
                                    if (items[exIdx].id === it.id) {
                                        if (it.shortcode && it.shortcode.indexOf("post_") === -1) {
                                            items[exIdx].shortcode = it.shortcode;
                                        }
                                        if (it.carousel_urls && it.carousel_urls.length > items[exIdx].carousel_urls.length) {
                                            items[exIdx].carousel_urls = it.carousel_urls;
                                            items[exIdx].carousel_count = it.carousel_urls.length;
                                            items[exIdx].is_carousel = it.is_carousel;
                                        }
                                        if (it.media_url && !items[exIdx].media_url) {
                                            items[exIdx].media_url = it.media_url;
                                        }
                                        break;
                                    }
                                }
                            }
                        }
                    }

                    var pageInfo = conn.page_info || {};
                    endCursor = pageInfo.end_cursor || null;
                    hasNextPage = !!pageInfo.has_next_page;
                    pageSuccess = true;
                    log("[JsExtractor] Feed page " + pageCount + " via doc_id " + docId + " edges: " + currentEdgesCount + ", newly added: " + addedThisPage + " (total feed items: " + items.length + ", has_next: " + hasNextPage + ")");
                    break;
                }

                // 2. Fallback: Endpoint REST feed pengguna
                var resolvedUid = userId || (tokens ? tokens.user_id : null) || (profileData ? profileData.user_id : null);
                if (!pageSuccess && resolvedUid) {
                    try {
                        var feedUrl = "https://www.instagram.com/api/v1/feed/user/" + encodeURIComponent(resolvedUid) + "/?count=12";
                        if (endCursor) feedUrl += "&max_id=" + encodeURIComponent(endCursor);
                        var feedRes = fetch(feedUrl, { headers: headers });
                        log("[JsExtractor] REST feed/user status: " + (feedRes ? feedRes.status : "null") + ", body: " + (feedRes && feedRes.body ? feedRes.body.substring(0, 200) : "empty"));
                        if (feedRes && feedRes.status === 200 && feedRes.body) {
                            var fRaw = feedRes.body;
                            if (fRaw.indexOf("for (;;);") === 0) fRaw = fRaw.substring(9);
                            if (fRaw.indexOf("{") === 0) {
                                var fData = JSON.parse(fRaw);
                                var fItems = fData.items || (fData.data ? fData.data.items : []);
                                if (fItems && fItems.length > 0) {
                                    log("[JsExtractor] REST feed/user returned " + fItems.length + " items!");
                                    currentEdgesCount = fItems.length;
                                    for (var fi = 0; fi < fItems.length; fi++) {
                                        var itm = parseNodeToItem(fItems[fi], items.length + 1);
                                        if (itm && !seenIds[itm.id]) {
                                            seenIds[itm.id] = true;
                                            items.push(itm);
                                            addedThisPage++;
                                        }
                                    }
                                    endCursor = fData.next_max_id || null;
                                    hasNextPage = !!fData.more_available && !!endCursor;
                                    pageSuccess = true;
                                }
                            }
                        }
                    } catch (fEx) {
                        log("[JsExtractor] REST feed/user error: " + fEx);
                    }
                }

                if (!pageSuccess || currentEdgesCount === 0 || !endCursor || !hasNextPage || endCursor === prevCursor) {
                    log("[JsExtractor] Feed pagination completed (pageSuccess=" + pageSuccess + ", edges=" + currentEdgesCount + ", hasNext=" + hasNextPage + ")");
                    break;
                }
                prevCursor = endCursor;
            }
        } catch (gqlEx) {
            log("[JsExtractor] paginateTimelineGraphQL exception: " + gqlEx);
        }
    }

    return {
        extract: function(target, sessionId, maxPosts) {
            var username = cleanUsername(target);
            if (!username) {
                return JSON.stringify({ success: false, error: "Username Instagram tidak valid." });
            }

            log("[JsExtractor] Extracting profile: @" + username + " (Has session: " + (!!sessionId) + ", len=" + (sessionId ? sessionId.length : 0) + ", snippet=" + (sessionId ? sessionId.substring(0, 40) : "") + ")");

            var profileData = {
                username: "@" + username,
                full_name: username,
                biography: "",
                profile_pic_url: "",
                followers_count: 0,
                following_count: 0,
                posts_count: 0,
                is_private: false,
                has_session: false,
                requires_session: true,
                items: []
            };

            var items = [];
            var seenIds = {};
            var tokens = { lsd: "", fb_dtsg: "", csrf: "", user_id: null, end_cursor: null, has_next_page: false };
            var userId = null;
            var hasSession = false;

            // 1. Ambil halaman HTML profil terlebih dahulu (mendapatkan token LSD, fb_dtsg, user_id, dan OpenGraph stats secara natural seperti navigasi browser)
            extractTimelineFromPublicHtml(username, sessionId, maxPosts || 100, items, profileData, tokens, seenIds);
            if (profileData.user_id) {
                userId = String(profileData.user_id);
            }

            // 2. Ekstraksi & Pagination Feed via GraphQL Relay 2026 (doc_id=29156678094015645 / 28544666141895803)
            if (sessionId && sessionId.trim().length > 5 && items.length < (maxPosts || 100)) {
                paginateTimelineGraphQL(username, sessionId, maxPosts || 100, items, tokens, seenIds, userId, profileData);
            }

            if (!userId) {
                userId = profileData.user_id || tokens.user_id || null;
            }

            // 3. Jika userId belum didapat dan sesi aktif disediakan, coba resolve melalui topsearch/HTML
            if (!userId && sessionId && sessionId.trim().length > 5) {
                userId = resolveUserId(username, sessionId);
            }

            // 4. Lengkapi bio, jumlah followers/following/postingan, dan foto profil HD via PolarisProfilePageContentQuery
            if (userId && sessionId && sessionId.trim().length > 5 && (!profileData.biography || profileData.followers_count === 0 || !profileData.profile_pic_url)) {
                fetchProfileInfoGraphQL(userId, username, sessionId, tokens, profileData);
            }

            // 5. Fallback terakhir: Coba web_profile_info HANYA jika feed masih kosong
            if (items.length === 0) {
                try {
                    var profileUrl = "https://www.instagram.com/api/v1/users/web_profile_info/?username=" + encodeURIComponent(username);
                    var res = fetch(profileUrl, { headers: createHeaders(sessionId, "https://www.instagram.com/" + username + "/") });
                    log("[JsExtractor] web_profile_info fallback status: " + (res ? res.status : "null"));
                    if (res && res.status === 200 && res.body && res.body.indexOf("{") === 0) {
                        var json = JSON.parse(res.body);
                        if (json.data && json.data.user) {
                            var u = json.data.user;
                            if (u.id && !userId) userId = String(u.id);
                            profileData.username = "@" + (u.username || username);
                            profileData.full_name = u.full_name || profileData.full_name || username;
                            profileData.biography = u.biography || profileData.biography || "";
                            profileData.profile_pic_url = u.profile_pic_url_hd || u.profile_pic_url || profileData.profile_pic_url || "";
                            if (u.edge_followed_by && u.edge_followed_by.count) profileData.followers_count = u.edge_followed_by.count;
                            if (u.edge_follow && u.edge_follow.count) profileData.following_count = u.edge_follow.count;
                            if (u.edge_owner_to_timeline_media && u.edge_owner_to_timeline_media.count) profileData.posts_count = u.edge_owner_to_timeline_media.count;
                            profileData.is_private = !!u.is_private;
                            extractTimelineFeed(u, maxPosts || 100, items, tokens, seenIds);
                        }
                    }
                } catch (pEx) {
                    log("[JsExtractor] web_profile_info fallback notice: " + pEx);
                }
            }

            // 6. Jika sesi aktif disediakan, ambil Reels, Stories & Highlights
            if (sessionId && sessionId.trim().length > 5 && !tokens.session_invalid) {
                hasSession = true;
                profileData.has_session = true;
                profileData.requires_session = false;

                if (userId) {
                    log("[JsExtractor] Resolving Reels, Stories and Highlights for user ID: " + userId);
                    extractReels(userId, sessionId, maxPosts, items, seenIds);
                    extractStories(userId, sessionId, items, tokens, username);
                    extractHighlights(userId, sessionId, items, tokens, username);
                } else {
                    log("[JsExtractor] Could not determine user ID, skipping Stories & Highlights");
                }

                if (tokens.session_invalid) {
                    var hasStOrHl = false;
                    for (var chk = 0; chk < items.length; chk++) {
                        if (items[chk].category === "Story" || items[chk].category === "Highlight") {
                            hasStOrHl = true;
                            break;
                        }
                    }
                    if (!hasStOrHl) {
                        profileData.has_session = false;
                        profileData.requires_session = true;
                    }
                }
            }

            profileData.user_id = userId || "";
            profileData.next_cursor = (tokens && tokens.end_cursor && hasSession) ? String(tokens.end_cursor) : "";
            profileData.has_more = Boolean(hasSession && tokens && tokens.has_next_page && tokens.end_cursor);
            profileData.items = items;
            profileData.posts_count = profileData.posts_count > 0 ? profileData.posts_count : items.length;

            return JSON.stringify({
                success: true,
                profile: profileData,
                items: items
            });
        },

        loadMoreProfile: function(target, userId, cursor, sessionId, count) {
            var username = cleanUsername(target);
            if (!username || !cursor || !sessionId || sessionId.trim().length <= 5) {
                return JSON.stringify({ success: true, items: [], next_cursor: "", has_more: false });
            }
            var items = [];
            var seenIds = {};
            var batchCount = count || 33;
            var headers = createHeaders(sessionId, "https://www.instagram.com/" + username + "/");
            var newCursor = "";
            var hasMore = false;
            try {
                var urls = [];
                if (userId && /^\d+$/.test(String(userId))) {
                    urls.push("https://www.instagram.com/api/v1/feed/user/" + encodeURIComponent(String(userId)) + "/?count=" + batchCount + "&max_id=" + encodeURIComponent(cursor));
                }
                urls.push("https://www.instagram.com/api/v1/feed/user/" + encodeURIComponent(username) + "/username/?count=" + batchCount + "&max_id=" + encodeURIComponent(cursor));
                for (var ui = 0; ui < urls.length; ui++) {
                    var res = fetch(urls[ui], { headers: headers });
                    if (res && res.status === 200 && res.body) {
                        var raw = res.body;
                        if (raw.indexOf("for (;;);") === 0) raw = raw.substring(9);
                        if (raw.indexOf("{") === 0) {
                            var data = JSON.parse(raw);
                            var fItems = data.items || [];
                            for (var i = 0; i < fItems.length; i++) {
                                var itm = parseNodeToItem(fItems[i], i + 1);
                                if (itm && !seenIds[itm.id]) {
                                    seenIds[itm.id] = true;
                                    items.push(itm);
                                }
                            }
                            newCursor = data.next_max_id ? String(data.next_max_id) : "";
                            hasMore = Boolean(data.more_available && newCursor && newCursor !== cursor);
                            break;
                        }
                    }
                }
            } catch (ex) {
                log("[JsExtractor] loadMoreProfile err: " + ex);
            }
            return JSON.stringify({
                success: true,
                items: items,
                next_cursor: newCursor,
                has_more: hasMore
            });
        },

        extractProfile: function(target, sessionId, maxPosts) {
            return this.extract(target, sessionId, maxPosts);
        },

        extractPost: function(targetUrl, sessionId) {
            var shortcode = extractShortcode(targetUrl);
            if (!shortcode) {
                return JSON.stringify({ success: false, error: "Format tautan Instagram tidak valid." });
            }

            log("[JsExtractor] Extracting post/media: " + shortcode + " from " + targetUrl);

            var hasSession = (sessionId && sessionId.trim().length > 5);

            // 0. Penanganan Khusus: Tautan Story / Highlight
            if (targetUrl.indexOf("/stories/") !== -1) {
                if (!hasSession) {
                    return JSON.stringify({
                        success: false,
                        is_private: true,
                        error: "Tautan Story Instagram memerlukan login akun. Silakan hubungkan akun Instagram Anda di menu Pengaturan."
                    });
                }

                // Coba ekstrak story via reels_media
                try {
                    // Extract username or reel_id
                    var mStoryUser = targetUrl.match(/\/stories\/([A-Za-z0-9_.-]+)\/([0-9A-Za-z_-]+)/i);
                    var mHighlight = targetUrl.match(/\/stories\/highlights\/([0-9A-Za-z_-]+)/i);

                    var reelId = null;
                    var targetItemId = shortcode;

                    if (mHighlight) {
                        var hlReelId = mHighlight[1];
                        var hlGqlVars = JSON.stringify({
                            reel_ids: [],
                            tag_names: [],
                            location_ids: [],
                            highlight_reel_ids: [hlReelId],
                            precomposed_overlay: false
                        });
                        var hlGqlUrl = "https://www.instagram.com/graphql/query/?query_hash=303a4ae99711322310f25250d988f3b7&variables=" + encodeURIComponent(hlGqlVars);
                        var hlGqlRes = fetch(hlGqlUrl, { headers: createHeaders(sessionId, "https://www.instagram.com/") });

                        if (hlGqlRes && hlGqlRes.status === 200 && hlGqlRes.body) {
                            var hlGqlData = JSON.parse(hlGqlRes.body);
                            var hlReels = (hlGqlData && hlGqlData.data && hlGqlData.data.reels_media) ? hlGqlData.data.reels_media : [];
                            if (hlReels.length > 0) {
                                var hlReel = hlReels[0];
                                var hlItems = hlReel.items || [];
                                var hlAuthor = (hlReel.owner && hlReel.owner.username) ? ("@" + hlReel.owner.username) : "@instagram";
                                var hlTitle = "Instagram Highlight - " + hlAuthor + " (" + hlItems.length + " Berkas)";

                                var carItems = [];
                                var directUrls = [];
                                for (var hi = 0; hi < hlItems.length; hi++) {
                                    var hIt = hlItems[hi];
                                    var hIsVid = !!hIt.is_video;
                                    var hThumb = hIt.display_url || "";
                                    if (!hThumb && hIt.display_resources && hIt.display_resources.length > 0) {
                                        hThumb = hIt.display_resources[hIt.display_resources.length - 1].src;
                                    }
                                    var hMedia = hThumb;
                                    if (hIsVid && hIt.video_resources && hIt.video_resources.length > 0) {
                                        hMedia = hIt.video_resources[hIt.video_resources.length - 1].src;
                                    }

                                    directUrls.push(hMedia);
                                    carItems.push({
                                        index: hi + 1,
                                        thumbnail_url: hThumb,
                                        media_url: hMedia,
                                        is_video: hIsVid,
                                        is_selected: true
                                    });
                                }

                                var firstThumb = carItems.length > 0 ? carItems[0].thumbnail_url : "";
                                return JSON.stringify({
                                    success: true,
                                    shortcode: hlReelId,
                                    title: hlTitle,
                                    author: hlAuthor,
                                    is_video: false,
                                    thumbnail_url: firstThumb,
                                    content_type: "Highlight",
                                    is_carousel: true,
                                    carousel_items: carItems,
                                    download_urls: directUrls
                                });
                            }
                        }
                    } else if (mStoryUser && mStoryUser[1] !== "highlights") {
                        var stUsername = mStoryUser[1];
                        var targetUserId = resolveUserId(stUsername, sessionId);
                        if (targetUserId) {
                            var stGqlVars = JSON.stringify({
                                reel_ids: [String(targetUserId)],
                                tag_names: [],
                                location_ids: [],
                                highlight_reel_ids: [],
                                precomposed_overlay: false
                            });
                            var stGqlUrl = "https://www.instagram.com/graphql/query/?query_hash=303a4ae99711322310f25250d988f3b7&variables=" + encodeURIComponent(stGqlVars);
                            var stGqlRes = fetch(stGqlUrl, { headers: createHeaders(sessionId, "https://www.instagram.com/") });
                            if (stGqlRes && stGqlRes.status === 200 && stGqlRes.body) {
                                var stGqlData = JSON.parse(stGqlRes.body);
                                var stReels = (stGqlData && stGqlData.data && stGqlData.data.reels_media) ? stGqlData.data.reels_media : [];
                                if (stReels.length > 0) {
                                    var stItems = stReels[0].items || [];
                                    var foundItem = null;
                                    for (var si = 0; si < stItems.length; si++) {
                                        var sIt = stItems[si];
                                        if (String(sIt.id) === targetItemId || String(sIt.pk) === targetItemId) {
                                            foundItem = sIt;
                                            break;
                                        }
                                    }
                                    if (!foundItem && stItems.length > 0) foundItem = stItems[0];
                                    if (foundItem) {
                                        var isVidStory = !!foundItem.is_video;
                                        var stThumb = foundItem.display_url || "";
                                        if (!stThumb && foundItem.display_resources && foundItem.display_resources.length > 0) {
                                            stThumb = foundItem.display_resources[foundItem.display_resources.length - 1].src;
                                        }
                                        var stMedia = stThumb;
                                        if (isVidStory && foundItem.video_resources && foundItem.video_resources.length > 0) {
                                            stMedia = foundItem.video_resources[foundItem.video_resources.length - 1].src;
                                        }

                                        var stAuthor = "@" + stUsername;
                                        var stTitle = "Instagram Story - " + stAuthor + " (" + shortcode + ")";
                                        return JSON.stringify({
                                            success: true,
                                            shortcode: shortcode,
                                            title: stTitle,
                                            author: stAuthor,
                                            is_video: isVidStory,
                                            thumbnail_url: stThumb,
                                            content_type: "Story",
                                            is_carousel: false,
                                            carousel_items: [],
                                            download_urls: [stMedia]
                                        });
                                    }
                                }
                            }
                        }

                        return JSON.stringify({
                            success: false,
                            is_private: false,
                            error: "Story Instagram @" + stUsername + " tidak ditemukan atau sudah kadaluwarsa (lewat dari 24 jam)."
                        });
                    }
                } catch (stEx) {
                    log("[JsExtractor] Story extraction notice: " + stEx);
                }

                return JSON.stringify({
                    success: false,
                    is_private: false,
                    error: "Tautan Story Instagram ini tidak ditemukan atau sudah kadaluwarsa (lewat dari 24 jam)."
                });
            }

            // 1. ENGINE UTAMA: Modern Instagram GraphQL Web Query via doc_id (0.4s Super Fast & 100% Data Lengkap)
            try {
                var csrf = "";
                if (typeof getCookie === "function") {
                    csrf = getCookie("instagram.com", "csrftoken");
                }
                if (!csrf) {
                    try {
                        fetch("https://www.instagram.com/", {
                            method: "HEAD",
                            headers: {
                                "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36"
                            }
                        });
                        if (typeof getCookie === "function") {
                            csrf = getCookie("instagram.com", "csrftoken");
                        }
                    } catch (hEx) { }
                }

                var gqlHeaders = {
                    "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36",
                    "x-ig-app-id": "936619743392459",
                    "x-asbd-id": "129477",
                    "X-Requested-With": "XMLHttpRequest",
                    "Content-Type": "application/x-www-form-urlencoded",
                    "Referer": "https://www.instagram.com/p/" + shortcode + "/"
                };
                if (csrf) {
                    gqlHeaders["x-csrftoken"] = csrf;
                }

                var cookieParts = [];
                if (hasSession) {
                    var sIdClean = sessionId.trim();
                    cookieParts.push("sessionid=" + sIdClean);
                    if (sIdClean.indexOf("%3A") !== -1) {
                        cookieParts.push("ds_user_id=" + sIdClean.split("%3A")[0]);
                    }
                }
                if (csrf) {
                    cookieParts.push("csrftoken=" + csrf);
                }
                if (cookieParts.length > 0) {
                    gqlHeaders["Cookie"] = cookieParts.join("; ");
                }

                var varsJson = JSON.stringify({
                    "shortcode": shortcode,
                    "__relay_internal__pv__PolarisAIGMMediaWebLabelEnabledrelayprovider": false
                });
                var postData = "doc_id=27128499623469141&variables=" + encodeURIComponent(varsJson);

                var gqlRes = fetch("https://www.instagram.com/graphql/query", {
                    method: "POST",
                    headers: gqlHeaders,
                    body: postData
                });

                if (gqlRes && gqlRes.status === 200 && gqlRes.body) {
                    var gData = JSON.parse(gqlRes.body);
                    var webInfo = (gData.data && gData.data.xdt_api__v1__media__shortcode__web_info) ? gData.data.xdt_api__v1__media__shortcode__web_info : null;
                    if (webInfo && webInfo.items && webInfo.items.length > 0) {
                        var gItem = webInfo.items[0];

                        var gUser = gItem.user || {};
                        var gAuthor = gUser.username ? ("@" + gUser.username) : "@instagram";
                        var gCap = (gItem.caption && gItem.caption.text) ? gItem.caption.text : "";
                        var gTitle = gCap ? gCap.split("\n")[0].substring(0, 120) : ("Instagram - " + shortcode);

                        var gMediaCount = (gItem.carousel_media && gItem.carousel_media.length) ? gItem.carousel_media.length : 1;
                        var gIsCar = Boolean(gMediaCount > 1);
                        var gIsVid = Boolean((gItem.media_type === 2) || (gItem.product_type === "clips") || (gItem.video_versions && gItem.video_versions.length > 0));

                        var gThumb = "";
                        if (gItem.image_versions2 && gItem.image_versions2.candidates && gItem.image_versions2.candidates.length > 0) {
                            gThumb = gItem.image_versions2.candidates[0].url;
                        }

                        var gDirectUrls = [];
                        var gCarouselItems = [];

                        if (gIsCar) {
                            for (var ci = 0; ci < gItem.carousel_media.length; ci++) {
                                var sNode = gItem.carousel_media[ci];
                                var sThumb = (sNode.image_versions2 && sNode.image_versions2.candidates && sNode.image_versions2.candidates.length > 0)
                                    ? sNode.image_versions2.candidates[0].url : "";
                                var sIsVid = Boolean(sNode.media_type === 2 || (sNode.video_versions && sNode.video_versions.length > 0));
                                var sMedia = (sIsVid && sNode.video_versions && sNode.video_versions.length > 0)
                                    ? sNode.video_versions[0].url : sThumb;

                                if (sMedia) gDirectUrls.push(sMedia);
                                gCarouselItems.push({
                                    index: ci + 1,
                                    thumbnail_url: sThumb,
                                    media_url: sMedia,
                                    is_video: sIsVid,
                                    is_selected: true
                                });
                            }
                            if (gCarouselItems.length > 0 && gCarouselItems[0].thumbnail_url) {
                                gThumb = gCarouselItems[0].thumbnail_url;
                            }
                        } else if (gIsVid && gItem.video_versions && gItem.video_versions.length > 0) {
                            gDirectUrls.push(gItem.video_versions[0].url);
                        } else if (gThumb) {
                            gDirectUrls.push(gThumb);
                        }

                        log("[JsExtractor] Successfully extracted post via modern GraphQL doc_id: " + shortcode);
                        return JSON.stringify({
                            success: true,
                            shortcode: shortcode,
                            title: gTitle,
                            author: gAuthor,
                            is_video: gIsVid,
                            thumbnail_url: gThumb,
                            content_type: gIsCar ? "Carousel" : (gIsVid ? "Reel" : "Postingan"),
                            is_carousel: gIsCar,
                            carousel_items: gCarouselItems,
                            download_urls: gDirectUrls
                        });
                    }
                }
            } catch (gqlEx) {
                log("[JsExtractor] GraphQL doc_id notice: " + gqlEx);
            }

            // 2. Fallback: Instagram Media Info API
            var mediaId = shortcodeToMediaId(shortcode);
            if (mediaId) {
                try {
                    var apiUrl = "https://www.instagram.com/api/v1/media/" + mediaId + "/info/";
                    var apiRes = fetch(apiUrl, { headers: createHeaders(sessionId, "https://www.instagram.com/") });

                    if (apiRes && apiRes.status === 200 && apiRes.body) {
                        var data = JSON.parse(apiRes.body);
                        if (data.items && data.items.length > 0) {
                            var item = data.items[0];

                            var u = item.user || {};
                            var author = u.username ? ("@" + u.username) : "@instagram";
                            var cap = (item.caption && item.caption.text) ? item.caption.text : "";
                            var title = cap ? cap.split("\n")[0].substring(0, 120) : ("Instagram - " + shortcode);

                            var mType = item.media_type || 1;
                            var isVid = (mType === 2);
                            var isCar = (mType === 8);

                            var thumb = "";
                            if (item.image_versions2 && item.image_versions2.candidates && item.image_versions2.candidates.length > 0) {
                                thumb = item.image_versions2.candidates[0].url;
                            }

                            var downloadUrls = [];
                            var carouselItems = [];

                            if (isCar && item.carousel_media && item.carousel_media.length > 0) {
                                for (var c = 0; c < item.carousel_media.length; c++) {
                                    var sNode2 = item.carousel_media[c];
                                    var sThumb2 = (sNode2.image_versions2 && sNode2.image_versions2.candidates && sNode2.image_versions2.candidates.length > 0)
                                        ? sNode2.image_versions2.candidates[0].url : "";
                                    var sIsVid2 = (sNode2.media_type === 2 || (sNode2.video_versions && sNode2.video_versions.length > 0));
                                    var sMedia2 = (sIsVid2 && sNode2.video_versions && sNode2.video_versions.length > 0)
                                        ? sNode2.video_versions[0].url : sThumb2;
                                    if (sMedia2) downloadUrls.push(sMedia2);
                                    carouselItems.push({
                                        index: c + 1,
                                        thumbnail_url: sThumb2,
                                        media_url: sMedia2,
                                        is_video: sIsVid2,
                                        is_selected: true
                                    });
                                }
                                if (carouselItems.length > 0 && carouselItems[0].thumbnail_url) {
                                    thumb = carouselItems[0].thumbnail_url;
                                }
                            } else if (isVid && item.video_versions && item.video_versions.length > 0) {
                                downloadUrls.push(item.video_versions[0].url);
                            } else if (thumb) {
                                downloadUrls.push(thumb);
                            }

                            return JSON.stringify({
                                success: true,
                                shortcode: shortcode,
                                title: title,
                                author: author,
                                is_video: isVid,
                                thumbnail_url: thumb,
                                content_type: isCar ? "Carousel" : (isVid ? "Reel" : "Postingan"),
                                is_carousel: isCar,
                                carousel_items: carouselItems,
                                download_urls: downloadUrls
                            });
                        }
                    }
                } catch (apiEx) {
                    log("[JsExtractor] media/info notice: " + apiEx);
                }
            }

            // 2.5. Engine HTML Relay JSON (Googlebot) — Mengekstrak Carousel Lengkap (semua slide) & Video/Foto tanpa perlu login
            try {
                var gbPostUrl = (targetUrl.indexOf("/reel") !== -1)
                    ? ("https://www.instagram.com/reel/" + shortcode + "/")
                    : ("https://www.instagram.com/p/" + shortcode + "/");
                var gbHeaders = {
                    "User-Agent": "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)",
                    "Accept": "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
                    "Accept-Language": "en-US,en;q=0.9"
                };
                if (hasSession) {
                    var sidGb = sessionId.trim();
                    var cookieGb = "sessionid=" + sidGb;
                    if (sidGb.indexOf("%3A") !== -1) {
                        cookieGb += "; ds_user_id=" + sidGb.split("%3A")[0];
                    }
                    gbHeaders["Cookie"] = cookieGb;
                }

                var gbRes = fetch(gbPostUrl, { headers: gbHeaders });
                if (gbRes && gbRes.status === 200 && gbRes.body) {
                    var gbHtml = gbRes.body;
                    var scriptRe = /<script[^>]*type="application\/json"[^>]*>([\s\S]*?)<\/script>/gi;
                    var sMatch;
                    var foundPostObj = null;

                    var findPostNode = function (obj, depth) {
                        if (!obj || typeof obj !== "object" || depth > 22) return null;
                        if (obj.xdt_api__v1__media__shortcode__web_info &&
                            obj.xdt_api__v1__media__shortcode__web_info.items &&
                            obj.xdt_api__v1__media__shortcode__web_info.items.length > 0) {
                            return obj.xdt_api__v1__media__shortcode__web_info.items[0];
                        }
                        if ((obj.code === shortcode || obj.shortcode === shortcode) &&
                            (obj.carousel_media || obj.image_versions2 || obj.video_versions || obj.edge_sidecar_to_children)) {
                            return obj;
                        }
                        if (Array.isArray(obj)) {
                            for (var ai = 0; ai < obj.length; ai++) {
                                var rArr = findPostNode(obj[ai], depth + 1);
                                if (rArr) return rArr;
                            }
                            return null;
                        }
                        var keys = Object.keys(obj);
                        for (var ki = 0; ki < keys.length; ki++) {
                            var rObj = findPostNode(obj[keys[ki]], depth + 1);
                            if (rObj) return rObj;
                        }
                        return null;
                    };

                    while ((sMatch = scriptRe.exec(gbHtml)) !== null) {
                        var rawScript = sMatch[1];
                        if (!rawScript || (rawScript.indexOf(shortcode) === -1 && rawScript.indexOf("carousel_media") === -1 && rawScript.indexOf("xdt_api__v1__media__shortcode__web_info") === -1)) {
                            continue;
                        }
                        try {
                            var parsedScript = JSON.parse(rawScript);
                            foundPostObj = findPostNode(parsedScript, 0);
                            if (foundPostObj) break;
                        } catch (parseErr) { }
                    }

                    if (foundPostObj) {
                        var gbUser = foundPostObj.user || foundPostObj.owner || {};
                        var gbAuthor = gbUser.username ? ("@" + gbUser.username) : "@instagram";
                        var gbCap = (foundPostObj.caption && foundPostObj.caption.text) ? foundPostObj.caption.text : "";
                        var gbTitle = gbCap ? gbCap.split("\n")[0].substring(0, 120) : ("Instagram - " + shortcode);

                        var gbSlides = foundPostObj.carousel_media || [];
                        var gbIsCar = Boolean(gbSlides && gbSlides.length > 1);
                        var gbIsVid = Boolean(foundPostObj.media_type === 2 || foundPostObj.is_video === true || foundPostObj.product_type === "clips" || (foundPostObj.video_versions && foundPostObj.video_versions.length > 0));

                        var gbThumb = "";
                        if (foundPostObj.image_versions2 && foundPostObj.image_versions2.candidates && foundPostObj.image_versions2.candidates.length > 0) {
                            gbThumb = foundPostObj.image_versions2.candidates[0].url;
                        } else if (foundPostObj.display_uri) {
                            gbThumb = foundPostObj.display_uri;
                        } else if (foundPostObj.display_url) {
                            gbThumb = foundPostObj.display_url;
                        }

                        var gbDownloadUrls = [];
                        var gbCarouselItems = [];

                        if (gbIsCar) {
                            for (var gi = 0; gi < gbSlides.length; gi++) {
                                var gSlide = gbSlides[gi];
                                var gsThumb = (gSlide.image_versions2 && gSlide.image_versions2.candidates && gSlide.image_versions2.candidates.length > 0)
                                    ? gSlide.image_versions2.candidates[0].url
                                    : (gSlide.display_uri || gSlide.display_url || "");
                                var gsIsVid = Boolean(gSlide.media_type === 2 || gSlide.is_video === true || (gSlide.video_versions && gSlide.video_versions.length > 0));
                                var gsMedia = (gsIsVid && gSlide.video_versions && gSlide.video_versions.length > 0)
                                    ? gSlide.video_versions[0].url
                                    : (gsIsVid && gSlide.video_url ? gSlide.video_url : gsThumb);

                                if (gsMedia) gbDownloadUrls.push(gsMedia);
                                gbCarouselItems.push({
                                    index: gi + 1,
                                    thumbnail_url: gsThumb,
                                    media_url: gsMedia,
                                    is_video: gsIsVid,
                                    is_selected: true
                                });
                            }
                            if (gbCarouselItems.length > 0 && gbCarouselItems[0].thumbnail_url) {
                                gbThumb = gbCarouselItems[0].thumbnail_url;
                            }
                        } else if (gbIsVid && foundPostObj.video_versions && foundPostObj.video_versions.length > 0) {
                            gbDownloadUrls.push(foundPostObj.video_versions[0].url);
                        } else if (gbIsVid && foundPostObj.video_url) {
                            gbDownloadUrls.push(foundPostObj.video_url);
                        } else if (gbThumb) {
                            gbDownloadUrls.push(gbThumb);
                        }

                        if (gbDownloadUrls.length > 0 || gbThumb) {
                            log("[JsExtractor] Successfully extracted post via Googlebot Relay JSON: " + shortcode + " (carousel=" + gbIsCar + ", count=" + gbCarouselItems.length + ")");
                            return JSON.stringify({
                                success: true,
                                shortcode: shortcode,
                                title: gbTitle,
                                author: gbAuthor,
                                is_video: gbIsVid,
                                thumbnail_url: gbThumb,
                                content_type: gbIsCar ? "Carousel" : (gbIsVid ? "Reel" : "Postingan"),
                                is_carousel: gbIsCar,
                                carousel_items: gbCarouselItems,
                                download_urls: gbDownloadUrls
                            });
                        }
                    }
                }
            } catch (gbEx) {
                log("[JsExtractor] Googlebot Relay post extraction notice: " + gbEx);
            }

            // 3. Fallback: Ekstraksi via Halaman Web HTML dengan Bot Crawler User-Agent
            var postUrl = "https://www.instagram.com/p/" + shortcode + "/";
            var botHeaders = {
                "User-Agent": "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)",
                "Accept": "*/*",
                "Accept-Language": "en-US,en;q=0.9"
            };
            if (hasSession) {
                var sid2 = sessionId.trim();
                var cookieStr2 = "sessionid=" + sid2;
                if (sid2.indexOf("%3A") !== -1) {
                    cookieStr2 += "; ds_user_id=" + sid2.split("%3A")[0];
                }
                botHeaders["Cookie"] = cookieStr2;
            }

            var res = fetch(postUrl, { headers: botHeaders });
            if (!res || res.status !== 200 || !res.body) {
                var htmlErrMsg = hasSession
                    ? "Konten atau akun ini bersifat Privat. Akun Instagram Anda harus mengikuti (follow) pemilik postingan ini."
                    : "Gagal mengambil data postingan Instagram. Konten mungkin bersifat Privat atau memerlukan login via Pengaturan.";
                return JSON.stringify({ success: false, is_private: true, error: htmlErrMsg });
            }

            var html = res.body;

            var mImg = html.match(/property="og:image"\s+content="([^"]+)"/) || html.match(/content="([^"]+)"\s+property="og:image"/);
            var fbThumb = mImg ? mImg[1].replace(/&amp;/g, "&") : "";

            var mTwTitle = html.match(/name="twitter:title"\s+content="([^"]+)"/) || html.match(/content="([^"]+)"\s+name="twitter:title"/);
            var mDesc = html.match(/name="description"\s+content="([^"]+)"/) || html.match(/content="([^"]+)"\s+name="description"/);
            var fbAuthor = "";
            if (mTwTitle) {
                var twClean = unescapeHtmlEntities(mTwTitle[1]);
                var am = twClean.match(/\(@?([A-Za-z0-9_.-]+)\)/);
                if (am) fbAuthor = "@" + am[1];
            }
            if (!fbAuthor && mDesc) {
                var descClean = unescapeHtmlEntities(mDesc[1]);
                var dm = descClean.match(/-\s*([A-Za-z0-9_.-]+)\s+on\s+/i);
                if (dm) fbAuthor = "@" + dm[1];
            }

            var mOgTitle = html.match(/property="og:title"\s+content="([^"]+)"/) || html.match(/content="([^"]+)"\s+property="og:title"/);

            var caption = "";
            if (mOgTitle) {
                var rawOg = unescapeHtmlEntities(mOgTitle[1]);
                var qm = rawOg.match(/:\s*"([^"]*)"/);
                if (qm) caption = qm[1];
                else caption = rawOg;
            } else if (mDesc) {
                var rawDesc = unescapeHtmlEntities(mDesc[1]);
                var qm2 = rawDesc.match(/:\s*"([^"]*)"/);
                if (qm2) caption = qm2[1];
                else caption = rawDesc;
            }

            var titleFallback = caption ? caption.split("\n")[0].substring(0, 120) : ("Instagram - " + shortcode);
            titleFallback = unescapeHtmlEntities(titleFallback);
            var isVideoFallback = targetUrl.indexOf("/reel") !== -1;

            var mVid = html.match(/property="og:video"\s+content="([^"]+)"/) || 
                       html.match(/content="([^"]+)"\s+property="og:video"/) ||
                       html.match(/property="og:video:secure_url"\s+content="([^"]+)"/);
            var videoUrlFallback = mVid ? mVid[1].replace(/&amp;/g, "&") : "";
            if (videoUrlFallback) {
                isVideoFallback = true;
            }

            var fbDownloadUrls = [];
            if (isVideoFallback && videoUrlFallback) {
                fbDownloadUrls.push(videoUrlFallback);
            } else if (fbThumb) {
                fbDownloadUrls.push(fbThumb);
            }

            if (fbDownloadUrls.length === 0 && !fbThumb) {
                var finalErr = hasSession
                    ? "Konten atau akun ini bersifat Privat. Akun Anda harus mengikuti (follow) pemilik postingan ini untuk dapat mengunduh."
                    : "Postingan ini tidak dapat diakses atau bersifat Privat. Hubungkan akun Instagram Anda di menu Pengaturan (atau ikuti akun tersebut jika privat).";
                return JSON.stringify({
                    success: false,
                    is_private: true,
                    error: finalErr
                });
            }

            return JSON.stringify({
                success: true,
                shortcode: shortcode,
                title: unescapeHtmlEntities(titleFallback),
                author: unescapeHtmlEntities(fbAuthor || "@instagram"),
                is_video: isVideoFallback,
                thumbnail_url: fbThumb,
                content_type: isVideoFallback ? "Reel" : "Postingan",
                is_carousel: false,
                carousel_items: [],
                download_urls: fbDownloadUrls
            });
        }
    };
})();
