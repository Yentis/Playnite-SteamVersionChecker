using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Packaging;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;
using Playnite.SDK.Models;
using SteamKit2;
using SteamVersionChecker.Properties;

namespace SteamVersionChecker.VersionCheckers
{
    internal class SteamVersion : IVersionChecker
    {
        private readonly SteamVersionChecker plugin;

        public SteamVersion(SteamVersionChecker plugin)
        {
            this.plugin = plugin;
        }

        public static Result<uint> GetSteamId(Game game)
        {
            try
            {
                var steamLink = (game.Links?.FirstOrDefault(link => link.Name.ToLower() == "steam"))
                    ?? throw new Exception("No Steam URL found");

                var linkSplit = steamLink.Url.Split(new[] { "/app/" }, StringSplitOptions.None);
                var steamIdString = linkSplit.ElementAtOrDefault(1)?.Split('/').FirstOrDefault()
                    ?? throw new Exception($"Could not find Steam ID in URL: {steamLink.Url}");

                var success = uint.TryParse(steamIdString, out var steamId);
                
                return success
                    ? Result.Ok(steamId)
                    : throw new Exception($"Invalid Steam ID: {steamId}");
            }
            catch (Exception e)
            {
                return Result.Fail<uint>(e);
            }
        }

        public async Task<Result<Dictionary<string, uint>>> GetManyLastUpdatedSeconds(IEnumerable<Game> games)
        {
            try
            {
                var dictionary = new Dictionary<string, uint>();
                var requests = new List<SteamApps.PICSRequest>();
                var steamGameIds = new Dictionary<uint, string>();
                var steamApps = plugin.steamApps ?? throw new Exception(strings.ErrorSteamAppsNotFound);

                foreach (var game in games)
                {
                    var gameId = game.Id.ToString();
                    var steamId = GetSteamId(game).GetOrThrow();

                    steamGameIds[steamId] = gameId;
                    requests.Add(new SteamApps.PICSRequest(steamId));
                }

                var productJobs = steamApps.PICSGetProductInfo(apps: requests, packages: Enumerable.Empty<SteamApps.PICSRequest>());

                var resultSet = await productJobs;
                if (resultSet.Results == null) throw new Exception("No results received");

                foreach (var productInfo in resultSet.Results)
                {
                    foreach (var appInfo in productInfo.Apps)
                    {
                        uint timeUpdated;

                        steamGameIds.TryGetValue(appInfo.Key, out var gameId);
                        if (gameId == null) throw new Exception($"Steam game with no entry found: {appInfo.Key}");

                        try
                        {
                            var depots = appInfo.Value.KeyValues["depots"] ?? throw new Exception($"{strings.ErrorDepotsNotFound}: {appInfo.Value}");
                            var branches = depots.Children.Find(child => child.Name == "branches") ?? throw new Exception($"{strings.ErrorBranchesNotFound}: {depots}");

                            var timeUpdatedString = branches.Children
                                .Where(branch => branch.Children.Any(child => child.Name == "timeupdated"))
                                .Select(branch => branch.Children.Find(child => child.Name == "timeupdated").Value)
                                .OrderByDescending(curTimeUpdated => curTimeUpdated)
                                .FirstOrDefault();

                            var success = uint.TryParse(timeUpdatedString, out timeUpdated);
                            if (!success) throw new Exception($"No timeupdated found: {depots}");

                        } catch (Exception)
                        {
                            timeUpdated = (await GetLastUpdatedSecondsSteamDb(appInfo.Key)).GetOrThrow();
                        }

                        dictionary[gameId] = timeUpdated;
                    }
                }

                return Result.Ok(dictionary);
            }
            catch (Exception e)
            {
                return Result.Fail<Dictionary<string, uint>>(e);
            }
        }

        private async Task<Result<uint>> GetLastUpdatedSecondsSteamDb(uint gameId)
        {
            try
            {
                var url = $"https://steamdb.info/api/PatchnotesRSS/?appid={gameId}";

                using var response = await plugin.httpClient.GetAsync(url);
                var content = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode) throw new Exception($"Request failed: {response.StatusCode} - {response.ReasonPhrase}\n{content}");

                var xmlDocument = new XmlDocument();
                xmlDocument.LoadXml(content);

                var date = xmlDocument.GetElementsByTagName("pubDate").Item(0)?.InnerText;
                var timeSeconds = (uint) DateTimeOffset.ParseExact(
                    date,
                    "ddd, dd MMM yyyy HH:mm:ss zzz",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal
                ).ToUnixTimeSeconds();

                return Result.Ok(timeSeconds);
            }
            catch (Exception e)
            {
                return Result.Fail<uint>(e);
            }
        }

        public bool IsMatch(Game game)
        {
            return GetSteamId(game).Success;
        }

        public async Task<Result<uint>> GetLastUpdatedSeconds(Game game)
        {
            try
            {
                var games = new[] { game };
                var lastUpdatedSecondsDictionary = (await GetManyLastUpdatedSeconds(games)).GetOrThrow();

                lastUpdatedSecondsDictionary.TryGetValue(game.Id.ToString(), out var lastUpdatedSeconds);
                
                return lastUpdatedSeconds <= 0
                    ? throw new NullReferenceException("No last updated seconds found")
                    : Result.Ok(lastUpdatedSeconds);
            }
            catch (Exception e)
            {
                return Result.Fail<uint>(e);
            }
        }

        public async Task<Result<string>> GetVersion(Game game)
        {
            var steamIdResult = GetSteamId(game);
            if (steamIdResult.Exception != null) return Result.Fail<string>(steamIdResult.Exception);
            var steamId = steamIdResult.GetOrThrow();
            
            try
            {
                var steamApps = plugin.steamApps ?? throw new Exception(strings.ErrorSteamAppsNotFound);
                var productJob = steamApps.PICSGetProductInfo(app: steamId, package: null);

                var resultSet = await productJob;
                var appInfo = resultSet.Results.FirstOrDefault()?.Apps[steamId] ?? throw new Exception($"Product info request failed: {resultSet.Results}");

                var depots = appInfo.KeyValues["depots"] ?? throw new Exception($"{strings.ErrorDepotsNotFound}: {appInfo}");
                var branches = depots.Children.Find(child => child.Name == "branches") ?? throw new Exception($"{strings.ErrorBranchesNotFound}: {depots}");

                var publicBranch = branches.Children.Find(child => child.Name == "public") ?? throw new Exception($"No public branch found: {branches}");
                var buildId = publicBranch.Children.Find(child => child.Name == "buildid")?.Value ?? throw new Exception($"No build ID found: {publicBranch}");

                return Result.Ok(buildId);
            }
            catch
            {
                return await GetVersionSteamDb(steamId);
            }
        }
        
        private async Task<Result<string>> GetVersionSteamDb(uint gameId)
        {
            try
            {
                var url = $"https://steamdb.info/api/PatchnotesRSS/?appid={gameId}";

                using var response = await plugin.httpClient.GetAsync(url);
                var content = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode) throw new Exception($"Request failed: {response.StatusCode} - {response.ReasonPhrase}\n{content}");

                var xmlDocument = new XmlDocument();
                xmlDocument.LoadXml(content);

                var version = xmlDocument.GetElementsByTagName("guid").Item(0)?.InnerText.Replace("build#", "");
                
                return version == null
                    ? throw new NullReferenceException("No version found")
                    : Result.Ok(version);
            }
            catch (Exception e)
            {
                return Result.Fail<string>(e);
            }
        }
    }
}
