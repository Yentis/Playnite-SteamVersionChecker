using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using AngleSharp;
using AngleSharp.Dom;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace SteamVersionChecker.VersionCheckers
{
    internal class NintendoVersion : IVersionChecker
    {
        private static readonly string NSwitch = "nintendo switch";
        private static readonly string NSwitch2 = "nintendo switch 2";
        private static readonly string N3Ds = "nintendo 3ds";
        private static readonly string NWiiU = "nintendo wii u";
        private static readonly string[] Platforms = { NSwitch, NSwitch2, N3Ds, NWiiU };
        
        private readonly HttpClient httpClient;
        private readonly IPlayniteAPI playniteApi;

        public NintendoVersion(HttpClient httpClient, IPlayniteAPI playniteApi)
        {
            this.httpClient = httpClient;
            this.playniteApi = playniteApi;
        }

        private async Task<Result<IEnumerable<string>>> GetUpdateUrls(Game game)
        {
            try
            {
                var url = $"https://en-americas-support.nintendo.com/app/answers/list/st/5/kw/how%20to%20update%20{Uri.EscapeUriString(game.Name)}/page/1";
                using var response = await httpClient.GetAsync(url);

                if (!response.IsSuccessStatusCode)
                {
                    throw new Exception($"Failed to get results for {game.Name}: {response.StatusCode} - {response.ReasonPhrase}");
                }

                var content = await response.Content.ReadAsStringAsync();
                var context = BrowsingContext.New(Configuration.Default);
                var document = await context.OpenAsync(request => request.Content(content));

                var elements = document.QuerySelectorAll("span.rn_ElementsData a");
                var matches = elements
                    .Where(element =>
                    {
                        var textContent = element.TextContent.ToLower();
                        return textContent.Contains("how to update") && textContent.Contains(game.Name.ToLower());
                    })
                    .Select(element =>
                    {
                        var updateUrl = element.GetAttribute("href") ?? throw new Exception($"Failed to get link for {game.Name}");
                        return $"https://en-americas-support.nintendo.com{updateUrl}";
                    });

                return Result.Ok(matches);
            } catch (Exception e)
            {
                return Result.Fail<IEnumerable<string>>(e);
            }
        }

        private MessageBoxResult ShowDialog(Game game, string title = "", string version = "", string releaseDate = "")
        {
            if (title.ToLower().Contains(game.Name.ToLower())) return MessageBoxResult.Yes;
            
            var message = $"No match for {game.Name} found\n";
            var messageBoxButton = MessageBoxButton.OKCancel;

            if (title != "")
            {
                message += $"\nFound possible match:\n{title}\nVer. {version} (Released {releaseDate})\n";
                message += "\nPress Yes to accept\nPress No to assume version 1";
                messageBoxButton = MessageBoxButton.YesNoCancel;
            }
            else
            {
                message += "\nPress OK to assume version 1";
            }

            message += "\nPress Cancel to abort";
                    
            return playniteApi.Dialogs.ShowMessage(message, "", messageBoxButton);
        }

        private Result<KeyValuePair<string, uint>> HandleDialogResult(Game game, MessageBoxResult result, string version = "", string releaseDate = "")
        {
            try
            {
                switch (result)
                {
                    case MessageBoxResult.Cancel:
                        throw new Exception($"Failed to get version for {game.Name}");
                    case MessageBoxResult.No or MessageBoxResult.OK when !game.ReleaseDate.HasValue:
                        throw new Exception($"Failed to get release date for {game.Name}");
                    case MessageBoxResult.No or MessageBoxResult.OK:
                    {
                        var releaseDateSeconds = (uint) new DateTimeOffset(game.ReleaseDate.Value.Date, TimeSpan.Zero).ToUnixTimeSeconds();
                        return Result.Ok(new KeyValuePair<string, uint>("1", releaseDateSeconds));
                    }
                    default:
                    {
                        if (version == "" || releaseDate == "")
                        {
                            throw new Exception($"No version found for {game.Name}");
                        }
                        
                        version = version.Replace(".", "");
                
                        var timeSeconds = (uint) DateTimeOffset.ParseExact(
                            releaseDate,
                            "MMMM d, yyyy",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal
                        ).ToUnixTimeSeconds();
                        
                        return Result.Ok(new KeyValuePair<string, uint>(version, timeSeconds));
                    }
                }
            } catch (Exception e)
            {
                return Result.Fail<KeyValuePair<string, uint>>(e);
            }
        }

        private KeyValuePair<string, string> GetDataFromContent(string content, IDocument document)
        {
            var updateMatch = Regex.Match(content, @"Ver\. (.*) \(Released (.*)\)");
            string version;
            string releaseDate;
            
            if (updateMatch.Success)
            {
                version = updateMatch.Groups[1].Value;
                releaseDate = updateMatch.Groups[2].Value;
            }
            else
            {
                var versionElement = document.QuerySelectorAll(".update-versions a").FirstOrDefault();
                version = versionElement.GetAttribute("name").Replace("v", "");
                releaseDate = versionElement.TextContent.Replace("Released ", "");
            }
            
            return new KeyValuePair<string, string>(version, releaseDate);
        }

        private async Task<Result<KeyValuePair<string, uint>>> GetGameData(Game game)
        {
            try
            {
                var updateUrls = (await GetUpdateUrls(game)).GetOrThrow();
                var results = updateUrls.Select(async url =>
                {
                    using var response = await httpClient.GetAsync(url);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new Exception($"Failed to get updates for {game.Name}: {response.StatusCode} - {response.ReasonPhrase}");
                    }
                
                    var content = await response.Content.ReadAsStringAsync();
                    var context = BrowsingContext.New(Configuration.Default);
                    var document = await context.OpenAsync(request => request.Content(content));

                    var title = document.QuerySelectorAll("h1").FirstOrDefault()?.TextContent?.Replace("How to Update ", "") ?? "";
                    var data = GetDataFromContent(content, document);
                    var version = data.Key;
                    var releaseDate = data.Value;
                
                    var dialogResult = ShowDialog(game, title, version, releaseDate);
                    return HandleDialogResult(game, dialogResult, version, releaseDate).GetOrThrow();
                });

                var curMax = new KeyValuePair<string, uint>("1", 0);
                foreach (var task in results)
                {
                    var pair = await task;
                    if (pair.Value > curMax.Value) curMax = pair;
                }

                if (curMax.Value != 0)
                {
                    return Result.Ok(curMax);
                }
                
                var result = ShowDialog(game);
                return HandleDialogResult(game, result);
            } catch (Exception e)
            {
                return Result.Fail<KeyValuePair<string, uint>>(e);
            }
        }

        public async Task<Result<uint>> GetLastUpdatedSeconds(Game game)
        {
            try
            {
                var gameData = (await GetGameData(game)).GetOrThrow();
                return Result.Ok(gameData.Value);
            } catch (Exception e)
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
            catch (Exception e) {
                return Result.Fail<Dictionary<string, uint>>(e);
            }
        }

        public async Task<Result<string>> GetVersion(Game game)
        {
            try
            {
                var gameData = (await GetGameData(game)).GetOrThrow();
                return Result.Ok(gameData.Key);
            } catch (Exception e)
            {
                return Result.Fail<string>(e);
            }
        }

        public bool IsMatch(Game game)
        {
            return game.Platforms.Any(x =>
            {
                var name = x.Name.ToLower().Trim();
                return Platforms.Contains(name);
            });
        }
    }
}
