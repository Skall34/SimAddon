using SimAddonLogger;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using System.Diagnostics;
using System.Text.Json;

namespace SimDataManager
{
    //class to manage connection details for the virtual airline site
    public class SiteConnection
    {
        public string BASEURL { get; set; }

        // Keep a cookie jar so subsequent requests can reuse the session (like a browser)
        private readonly CookieContainer _cookieJar = new CookieContainer();

        // Session token detected after a successful login in the external browser
        public string SessionToken { get; private set; } = string.Empty;
        public string SessionTokenName { get; private set; } = string.Empty;

        // User info returned by the check_session endpoint
        public int? UserId { get; private set; }
        public string UserCallsign { get; private set; } = string.Empty;

        public enum ConnectionStatus
        {
            Unknown,
            Connected,
            Disconnected,
        };
        public ConnectionStatus Status { get; set; }

        public SiteConnection(string siteURL)
        {
            BASEURL = siteURL;

            SessionToken = string.Empty;
            SessionTokenName = string.Empty;
            UserId = null;
            UserCallsign = string.Empty;
            Status = ConnectionStatus.Unknown;

        }

        /// <summary>
        /// Open the system browser to the site's login page and wait for a redirect back to a local callback.
        /// If the site redirects back with a token/session id in the query or POST body, the token will be stored
        /// in SessionToken and also added to the internal cookie jar for future requests.
        /// Returns the captured token (string) when the flow completed, empty string on timeout or error.
        /// Note: This requires that the site accepts a return/redirect/next/callback parameter pointing to a localhost URL
        /// and will redirect the browser there after a successful login.
        /// </summary>
        /// <param name="timeoutSeconds">Number of seconds to wait for the browser callback (default 120s)</param>
        public async Task<string> Login(int timeoutSeconds = 120)
        {
            if (string.IsNullOrWhiteSpace(BASEURL))
            {
                Status = ConnectionStatus.Disconnected;
                Logger.WriteLine("Login: BASEURL not set.");
                return string.Empty;
            }

            Logger.WriteLine($"Login: opening login page {BASEURL.TrimEnd('/')}/login.php in default browser");

            // Prepare a local callback listener
            int port;
            try
            {
                port = GetFreePort();
            }
            catch (Exception ex)
            {
                Status = ConnectionStatus.Disconnected;
                Logger.WriteLine("Login: could not find free port: " + ex.Message);
                return string.Empty;
            }

            string state = Guid.NewGuid().ToString("N");
            string callbackPrefix = $"http://127.0.0.1:{port}/simaddon-callback/"; // must end with '/'
            string callbackUrl = callbackPrefix + "?token=" + Uri.EscapeDataString(state);
            string phpUrl = BASEURL.TrimEnd('/') + "/login.php";

            // Build login URL with common redirect parameter names (server may honor one of them)
            string loginUrl = phpUrl + "?" +
                                "token=" + Uri.EscapeDataString(state) + "&" +
                              "redirect=" + Uri.EscapeDataString(callbackUrl);

            using (var listener = new HttpListener())
            {
                try
                {
                    listener.Prefixes.Add(callbackPrefix);
                    listener.Start();
                }
                catch (Exception ex)
                {
                    Status = ConnectionStatus.Disconnected;
                    Logger.WriteLine("Login: failed to start local listener: " + ex.Message);
                    return string.Empty;
                }

                // Open the default browser to the login URL
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = loginUrl,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    Status = ConnectionStatus.Disconnected;
                    Logger.WriteLine("Login: could not open browser: " + ex.Message);
                    try { listener.Stop(); } catch { }
                    return string.Empty;
                }

                // Wait for incoming callback or timeout
                Task<HttpListenerContext> contextTask = listener.GetContextAsync();
                Task delayTask = Task.Delay(TimeSpan.FromSeconds(timeoutSeconds));
                Task completed = await Task.WhenAny(contextTask, delayTask).ConfigureAwait(false);

                if (completed == delayTask)
                {
                    Status = ConnectionStatus.Disconnected;
                    Logger.WriteLine("Login: timeout waiting for browser callback");
                    try { listener.Stop(); } catch { }
                    return string.Empty;
                }

                HttpListenerContext context;
                try
                {
                    context = await contextTask.ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Status = ConnectionStatus.Disconnected;
                    Logger.WriteLine("Login: error receiving callback: " + ex.Message);
                    try { listener.Stop(); } catch { }
                    return string.Empty;
                }

                try
                {
                    // Read query string
                    var req = context.Request;
                    var qs = req.QueryString;

                    string foundKey = null;
                    string foundValue = null;

                    // Common token keys
                    string[] keysToCheck = new[] { "token", "session", "PHPSESSID", "sid", "sessionid", "sessid", "auth", "access_token" };
                    foreach (var k in keysToCheck)
                    {
                        var v = qs[k];
                        if (!string.IsNullOrEmpty(v))
                        {
                            foundKey = k;
                            foundValue = v;
                            break;
                        }
                    }

                    // If not found in GET params, and method is POST, try to read body
                    if (foundValue == null && string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
                    {
                        using var reader = new StreamReader(req.InputStream, req.ContentEncoding);
                        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(body))
                        {
                            // Parse form-encoded body
                            var pairs = body.Split('&', StringSplitOptions.RemoveEmptyEntries);
                            foreach (var pair in pairs)
                            {
                                var idx = pair.IndexOf('=');
                                if (idx <= 0) continue;
                                var k = Uri.UnescapeDataString(pair.Substring(0, idx));
                                var v = Uri.UnescapeDataString(pair.Substring(idx + 1));
                                if (keysToCheck.Contains(k, StringComparer.OrdinalIgnoreCase))
                                {
                                    foundKey = k;
                                    foundValue = v;
                                    break;
                                }
                            }
                        }
                    }

                    // If we found a token, store it. If not, fall back to the state value we originally sent.
                    SessionToken = !string.IsNullOrEmpty(foundValue) ? foundValue : state;
                    SessionTokenName = "simaddon_token"; // server expects this cookie name

                    Logger.WriteLine($"Login: captured session token {SessionTokenName}={SessionToken} (source key: {foundKey ?? "(state fallback)"})");
                    Status = ConnectionStatus.Connected;

                    // Add cookie for the site domain into the internal cookie jar so subsequent HttpClient calls include it
                    try
                    {
                        var baseUri = new Uri(BASEURL);
                        var cookieBase = new Uri($"{baseUri.Scheme}://{baseUri.Host}/");
                        var cookie = new Cookie(SessionTokenName, SessionToken) { Path = "/" };
                        _cookieJar.Add(cookieBase, cookie);
                        Logger.WriteLine("Login: session cookie added to internal cookie jar for " + cookieBase);
                    }
                    catch (Exception ex)
                    {
                        Logger.WriteLine("Login: could not add cookie to jar: " + ex.Message);
                    }

                    // Send a small response to the browser
                    try
                    {
                        context.Response.ContentType = "text/html; charset=utf-8";
                        string responseHtml = BuildLoginSuccessHtml(BASEURL, Random.Shared.Next());
                        byte[] buffer = Encoding.UTF8.GetBytes(responseHtml);
                        context.Response.ContentLength64 = buffer.Length;
                        await context.Response.OutputStream.WriteAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                        context.Response.OutputStream.Close();
                    }
                    catch (Exception ex)
                    {
                        Logger.WriteLine("Login: error sending response to browser: " + ex.Message);
                    }
                }
                finally
                {
                    try { listener.Stop(); } catch { }
                }

                // Return the token we stored (may be the original state if server did not include a different token)
                return SessionToken;
            }
        }

        // Photos d'avions publiées par le site (dossier assets/images), tirées au hasard
        private static readonly string[] LoginPagePhotos = { "A319.jpg", "Toliss A321.jpg", "DC3.png", "opliner.jpg" };

        /// <summary>
        /// Page affichée dans le navigateur après la connexion : logo, icône d'onglet et photo
        /// d'avion chargés depuis le site. Si l'adresse du site n'est pas valide, la page reste
        /// lisible, sans image.
        /// </summary>
        public static string BuildLoginSuccessHtml(string baseUrl, int seed)
        {
            string site = null;
            if (Uri.TryCreate((baseUrl ?? string.Empty).Trim(), UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                site = uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/";
            }

            string Img(string file) => WebUtility.HtmlEncode(site + "assets/images/" + Uri.EscapeDataString(file));
            string photo = LoginPagePhotos[(int)((uint)seed % (uint)LoginPagePhotos.Length)];

            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang=\"fr\"><head><meta charset=\"utf-8\"/>");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>");
            sb.Append("<title>SimAddon - Connexion réussie</title>");
            if (site != null)
                sb.Append("<link rel=\"icon\" type=\"image/png\" href=\"").Append(Img("favicon-16x16.png")).Append("\"/>");
            sb.Append("<style>");
            sb.Append("body{margin:0;font-family:'Segoe UI',Tahoma,Geneva,Verdana,sans-serif;background:#f7f7fa;color:#222;text-align:center}");
            sb.Append("header{background:#004080;padding:14px}");
            sb.Append("header img{height:64px;max-width:90%}");
            sb.Append("main{max-width:760px;margin:0 auto;padding:24px 16px}");
            sb.Append("h1{color:#004080;font-size:1.8em;margin:.4em 0}");
            sb.Append(".photo{width:100%;max-height:420px;object-fit:cover;border-radius:10px;box-shadow:0 4px 16px rgba(0,0,0,.2);margin:16px 0}");
            sb.Append("p{font-size:1.1em;margin:.5em 0}.en{color:#666;font-size:.95em}");
            sb.Append("</style></head><body>");
            if (site != null)
                sb.Append("<header><img src=\"").Append(Img("logo.png")).Append("\" alt=\"Logo\" onerror=\"this.style.display='none'\"/></header>");
            sb.Append("<main><h1>&#9992; Connexion réussie</h1>");
            if (site != null)
                sb.Append("<img class=\"photo\" src=\"").Append(Img(photo)).Append("\" alt=\"\" onerror=\"this.style.display='none'\"/>");
            sb.Append("<p>Vous pouvez fermer cet onglet et revenir à SimAddon. Bon vol !</p>");
            sb.Append("<p class=\"en\">You can close this tab and go back to SimAddon. Have a nice flight!</p>");
            sb.Append("</main></body></html>");
            return sb.ToString();
        }

        private static int GetFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        public async void Logout()
        {
            string phpUrl = BASEURL.TrimEnd('/') + "/logout.php";
            var handler = new HttpClientHandler
            {
                CookieContainer = _cookieJar,
                UseCookies = true,
                AllowAutoRedirect = true
            };
            using (var client = new HttpClient(handler))
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT) SimAddon/1.0");
                try
                {
                    using var response = await client.GetAsync(phpUrl).ConfigureAwait(false);
                    Logger.WriteLine("Logout response status: " + response.StatusCode);
                }
                catch (Exception ex)
                {
                    Logger.WriteLine("Erreur lors de la déconnexion : " + ex.Message);
                }
            }

            // Clear stored session token
            SessionToken = string.Empty;
            SessionTokenName = string.Empty;
            try
            {
                // Create a new cookie jar to forget cookies
                // Note: HttpClient instances that used the old _cookieJar will still have their own copy; creating a fresh jar avoids reuse
                // for subsequent new HttpClientHandlers we create using this instance.
                // We keep the field readonly, so we can't replace it; instead clear entries by enumerating domains is not exposed —
                // so for simplicity we leave it and rely on logout request above to invalidate server session.
            }
            catch { }
            Status = ConnectionStatus.Disconnected;
        }

        /// <summary>
        /// Check session on the server. Optionally provide a token (e.g. returned by Login) - the method will
        /// add the token as a cookie and also append it to the request as a GET parameter so the server can pick it
        /// using $_COOKIE['simaddon_token'] or $_GET['token'].
        /// </summary>
        public async Task<bool> CheckSession(string token = null)
        {
            if (string.IsNullOrWhiteSpace(BASEURL))
            {
                Logger.WriteLine("CheckSession: BASEURL not set.");
                Status = ConnectionStatus.Disconnected;
                return false;
            }

            // If a token is provided, store it locally and make sure the cookie jar contains it
            if (!string.IsNullOrEmpty(token))
            {
                SessionToken = token;
                SessionTokenName = "simaddon_token";
                try
                {
                    var baseUri = new Uri(BASEURL);
                    var cookieBase = new Uri($"{baseUri.Scheme}://{baseUri.Host}/");
                    var cookie = new Cookie(SessionTokenName, SessionToken) { Path = "/" };
                    _cookieJar.Add(cookieBase, cookie);
                    Logger.WriteLine("CheckSession: added session cookie to jar for " + cookieBase);
                }
                catch (Exception ex)
                {
                    Logger.WriteLine("CheckSession: could not add cookie to jar: " + ex.Message);
                }
            }

            string phpUrl = BASEURL.TrimEnd('/') + "/api/api_check_session.php";

            // If we have a token, also append it as a GET parameter so the server can use $_GET['token'] fallback
            if (!string.IsNullOrEmpty(SessionToken))
            {
                phpUrl += (phpUrl.Contains("?") ? "&" : "?") + "token=" + Uri.EscapeDataString(SessionToken);
            }

            var handler = new HttpClientHandler
            {
                CookieContainer = _cookieJar,
                UseCookies = true,
                AllowAutoRedirect = false // we want to detect redirects
            };

            using (var client = new HttpClient(handler))
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT) SimAddon/1.0");
                try
                {
                    using var response = await client.GetAsync(phpUrl).ConfigureAwait(false);
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                    {
                        // Detect common redirect to login page
                        if ((response.StatusCode == HttpStatusCode.Found || response.StatusCode == HttpStatusCode.SeeOther || response.StatusCode == HttpStatusCode.TemporaryRedirect)
                            && response.Headers.Location != null)
                        {
                            if (response.Headers.Location.ToString().IndexOf("login.php", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                Logger.WriteLine("CheckSession: server redirected to login page.");
                                UserId = null;
                                UserCallsign = string.Empty;
                                Status = ConnectionStatus.Disconnected;
                                return false;
                            }
                        }

                        Logger.WriteLine("CheckSession: non-success status " + response.StatusCode + ", body length " + (body?.Length ?? 0));
                        // continue to try to parse body if any
                    }

                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        try
                        {
                            using JsonDocument doc = JsonDocument.Parse(body);
                            var root = doc.RootElement;
                            if (root.ValueKind == JsonValueKind.Object)
                            {
                                if (root.TryGetProperty("authenticated", out var a))
                                {
                                    bool authenticated = false;
                                    if (a.ValueKind == JsonValueKind.True) authenticated = true;
                                    else if (a.ValueKind == JsonValueKind.False) authenticated = false;
                                    else if (a.ValueKind == JsonValueKind.Number) authenticated = a.GetInt32() != 0;

                                    if (authenticated)
                                    {
                                        // extract user
                                        if (root.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object)
                                        {
                                            if (user.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number)
                                            {
                                                try { UserId = id.GetInt32(); } catch { UserId = null; }
                                            }
                                            else
                                            {
                                                UserId = null;
                                            }

                                            if (user.TryGetProperty("callsign", out var cs) && cs.ValueKind == JsonValueKind.String)
                                            {
                                                UserCallsign = cs.GetString() ?? string.Empty;
                                            }
                                            else
                                            {
                                                UserCallsign = string.Empty;
                                            }
                                        }

                                        Logger.WriteLine($"CheckSession: authenticated user id={UserId} callsign='{UserCallsign}'");
                                        Status = ConnectionStatus.Connected;
                                        return true;
                                    }
                                    else
                                    {
                                        Logger.WriteLine("CheckSession: authenticated=false");
                                        UserId = null;
                                        UserCallsign = string.Empty;
                                        Status = ConnectionStatus.Disconnected;
                                        return false;
                                    }
                                }
                            }
                        }
                        catch (JsonException ex)
                        {
                            Logger.WriteLine("CheckSession: invalid JSON response: " + ex.Message);
                        }
                    }

                    // fallback: if we got HTTP 200 and no explicit JSON, assume session valid
                    if (response.IsSuccessStatusCode)
                    {
                        Logger.WriteLine("CheckSession: HTTP 200 with no JSON authenticated field; assuming session valid.");
                        Status = ConnectionStatus.Connected;
                        return true;
                    }

                    UserId = null;
                    UserCallsign = string.Empty;
                    Status = ConnectionStatus.Disconnected;
                    return false;
                }
                catch (Exception ex)
                {
                    Logger.WriteLine("CheckSession: error checking session: " + ex.Message);
                    UserId = null;
                    UserCallsign = string.Empty;
                    Status = ConnectionStatus.Disconnected;
                    return false;
                }
            }
        }
    }
}
