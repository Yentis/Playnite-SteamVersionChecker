#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Playnite.SDK.Models;

namespace SteamVersionChecker
{
    internal interface IVersionChecker
    {
        bool IsMatch(Game game);
        Task<Result<uint>> GetLastUpdatedSeconds(Game game);
        Task<Result<Dictionary<string, uint>>> GetManyLastUpdatedSeconds(IEnumerable<Game> games);
        Task<Result<string>> GetVersion(Game game);
    }
}
