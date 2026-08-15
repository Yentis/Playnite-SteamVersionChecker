#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Playnite.SDK;
using Playnite.SDK.Models;
using SteamKit2;

namespace SteamVersionChecker
{
    internal class GooglePlayVersion : IVersionChecker
    {
        private readonly SteamVersionChecker plugin;

        public GooglePlayVersion(SteamVersionChecker plugin) {
            this.plugin = plugin;
        }

        private string? GetUrl(Game game)
        {
            var googlePlayLink = game.Links?.FirstOrDefault(link => link.Url.Contains("play.google.com"));
            return googlePlayLink?.Url;
        }

        private async Task<Result<string>> GetPage(Game game)
        {
            try
            {
                var url = GetUrl(game) ?? throw new Exception("No Google Play URL found");

                using HttpResponseMessage response = await plugin.httpClient.GetAsync(url);
                if (!response.IsSuccessStatusCode) throw new Exception($"Request failed: {response.StatusCode} - {response.ReasonPhrase}");

                var htmlText = await response.Content.ReadAsStringAsync();
                return Result.Ok(htmlText);
            }
            catch (Exception e) {
                return Result.Fail<string>(e);
            }
        }

        public bool IsMatch(Game game)
        {
            return GetUrl(game) != null;
        }

        public async Task<Result<uint>> GetLastUpdatedSeconds(Game game)
        {
            try
            {
                var htmlText = (await GetPage(game)).GetOrThrow();

                var match = Regex.Match(htmlText, @">Updated on<\/div><div[^>]*>([^<]+)");
                var date = match.Groups[1].Value;
                var dateTime = DateTime.Parse(date);

                var timeSeconds = new DateTimeOffset(dateTime).ToUnixTimeSeconds();
                if (timeSeconds <= 0) throw new Exception($"Invalid time: {timeSeconds}");

                return Result.Ok((uint) timeSeconds);
            }
            catch (Exception e) {
                return Result.Fail<uint>(e);
            }
        }

        public async Task<Result<Dictionary<string, uint>>> GetManyLastUpdatedSeconds(IEnumerable<Game> games)
        {
            try
            {
                var i = 0;
                var dictionary = new Dictionary<string, uint>();

                foreach (var game in games)
                {
                    var gameId = game.Id.ToString();

                    if (i != 0)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(1));
                    }

                    var updatedSeconds = (await GetLastUpdatedSeconds(game)).GetOrThrow();
                    dictionary[gameId] = updatedSeconds;

                    i++;
                }

                return Result.Ok(dictionary);
            }
            catch (Exception e) {
                return Result.Fail<Dictionary<string, uint>>(e);
            }
        }

        public async Task<Result<string>> GetVersion(Game game)
        {
            try
            {
                var htmlText = (await GetPage(game)).GetOrThrow();

                var match = Regex.Match(htmlText, @",\[\[\[""(\d*\.\d*\.\d*)""]]");
                var version = match.Groups[1].Value.Replace(".", "");

                if (String.IsNullOrEmpty(version)) throw new Exception("No version found");
                return Result.Ok(version);
            }
            catch (Exception e) {
                return Result.Fail<string>(e);
            }
        }
    }
}
