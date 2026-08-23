using AngleSharp;
using Newtonsoft.Json;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;

namespace SteamVersionChecker.VersionCheckers
{

    internal class PlaystationVersion : IVersionChecker
    {
        private class GameData
        {
            public string sku;
        }

        private class KeyData
        {
            public string titleid;
            public string key;
        }

        private class LoadPatchesResponse
        {
            public Patch[] patches;
        }

        private class Patch
        {
            public bool is_latest;
            public string version;
            public string creation_date;

            public Patch(string version, string creationDate = null)
            {
                is_latest = true;
                this.version = version;
                creation_date = creationDate;
            }
        }

        private readonly HttpClient httpClient;

        public PlaystationVersion(HttpClient httpClient)
        {
            this.httpClient = httpClient;
        }

        private async Task<Result<string>> GetTitleId(Game game)
        {
            try
            {
                var link = game.Links.FirstOrDefault(link => link.Name.ToLower() == "playstation") ?? throw new Exception("No Playstation link found, please add one");
                using var response = await httpClient.GetAsync(link.Url);

                if (!response.IsSuccessStatusCode)
                {
                    throw new Exception($"{response.StatusCode} - {response.ReasonPhrase}");
                }

                var content = await response.Content.ReadAsStringAsync();
                var match = Regex.Match(content, @"-(CUSA\d{5})_00-");
                var titleId = match.Groups[1].Value;

                return Result.Ok(titleId);
            }
            catch (Exception e)
            {
                return Result.Fail<string>(e);
            }
        }

        private string GetUpdateUrl(string titleId)
        {
            var baseUrl = "http://gs-sec.ww.np.dl.playstation.net/plo/np";
            var data = Encoding.UTF8.GetBytes($"np_{titleId}");
            var key = Utils.FromHexString("AD62E37F905E06BC19593142281C112CEC0E7EC3E97EFDCAEFCDBAAFA6378D84");

            using var hmac = new HMACSHA256(key);
            var hash = Utils.ToHexString(hmac.ComputeHash(data)).ToLowerInvariant();

            return $"{baseUrl}/{titleId}/{hash}/{titleId}-ver.xml";
        }

        private async Task<Result<Patch>> GetPatchData(string updateUrl)
        {
            try
            {
                using var response = await httpClient.GetAsync(updateUrl);
                if (response.StatusCode == HttpStatusCode.NotFound) return Result.Ok<Patch>(null);

                if (!response.IsSuccessStatusCode)
                {
                    throw new Exception($"{response.StatusCode} - {response.ReasonPhrase}");
                }

                var content = await response.Content.ReadAsStringAsync();
                var xmlDocument = new XmlDocument();
                xmlDocument.LoadXml(content);

                var package = xmlDocument.GetElementsByTagName("package").Item(0);
                if (package == null) return Result.Ok<Patch>(null);

                return Result.Ok(new Patch(version: package.Attributes["version"].InnerText));
            }
            catch (Exception e)
            {
                return Result.Fail<Patch>(e);
            }
        }

        private async Task<Result<KeyData>> GetKeyData(string titleId)
        {
            try
            {
                var url = $"https://orbispatches.com/{titleId}";
                using var response = await httpClient.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                {
                    throw new Exception($"{response.StatusCode} - {response.ReasonPhrase}");
                }

                var content = await response.Content.ReadAsStringAsync();
                var context = BrowsingContext.New(Configuration.Default);
                var document = await context.OpenAsync(request => request.Content(content));

                var keyJson = (document.GetElementById("dynpatch")?.GetAttribute("data-loadparams")) ?? throw new Exception("Key not found");
                var keyData = JsonConvert.DeserializeObject<KeyData>(keyJson);

                return Result.Ok(keyData);
            }
            catch (Exception e)
            {
                return Result.Fail<KeyData>(e);
            }
        }

        private async Task<Result<Patch>> GetOrbisPatchData(KeyData keyData)
        {
            try
            {
                var url = "https://orbispatches.com/api/internal/loadpatches";
                var json = JsonConvert.SerializeObject(keyData);
                using var response = await httpClient.PostAsync(url, new StringContent(json));

                if (!response.IsSuccessStatusCode)
                {
                    throw new Exception($"{response.StatusCode} - {response.ReasonPhrase}");
                }

                var content = await response.Content.ReadAsStringAsync();
                var loadPatchesResponse = JsonConvert.DeserializeObject<LoadPatchesResponse>(content);
                var patch = loadPatchesResponse.patches.FirstOrDefault(patch => patch.is_latest) ?? throw new Exception("Latest patch not found");

                return Result.Ok(patch);
            }
            catch (Exception e)
            {
                return Result.Fail<Patch>(e);
            }
        }

        public async Task<Result<uint>> GetLastUpdatedSeconds(Game game)
        {
            try
            {
                var titleId = (await GetTitleId(game)).GetOrThrow();
                var url = GetUpdateUrl(titleId);
                var patchData = (await GetPatchData(url)).GetOrThrow();

                if (patchData == null)
                {
                    var releaseDateSeconds = (uint)new DateTimeOffset(game.ReleaseDate.Value.Date, TimeSpan.Zero).ToUnixTimeSeconds();
                    return Result.Ok(releaseDateSeconds);
                }

                var keyData = (await GetKeyData(titleId)).GetOrThrow();
                var orbisPatchData = (await GetOrbisPatchData(keyData)).GetOrThrow();

                var timeSeconds = (uint)DateTimeOffset.ParseExact(
                    orbisPatchData.creation_date,
                    "yyyy-MM-dd",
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

        public async Task<Result<Dictionary<string, uint>>> GetManyLastUpdatedSeconds(IEnumerable<Game> games)
        {
            try
            {
                var dictionary = new Dictionary<string, uint>();

                foreach (var game in games)
                {
                    var gameId = game.Id.ToString();
                    var updatedSeconds = (await GetLastUpdatedSeconds(game)).GetOrThrow();
                    dictionary[gameId] = updatedSeconds;
                }

                return Result.Ok(dictionary);
            }
            catch (Exception e)
            {
                return Result.Fail<Dictionary<string, uint>>(e);
            }
        }

        public async Task<Result<string>> GetVersion(Game game)
        {
            try
            {
                var titleId = (await GetTitleId(game)).GetOrThrow();
                var url = GetUpdateUrl(titleId);
                var patchData = (await GetPatchData(url)).GetOrThrow() ?? new Patch("1");

                var version = patchData.version.Replace(".", "").TrimStart('0');
                return Result.Ok(version);
            }
            catch (Exception e)
            {
                return Result.Fail<string>(e);
            }
        }

        public bool IsMatch(Game game)
        {
            return game.Platforms.Any(platform =>
            {
                var name = platform.Name.ToLower().Trim();
                return name.Contains("playstation 4");
            });
        }
    }
}
