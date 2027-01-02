using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Song;
using YARG.Scores;

namespace YARG.Menu.History
{
    internal sealed class SongHistoryRecords
    {
        private readonly Dictionary<HashWrapper, List<GameRecord>> _gamesBySong;
        private readonly Dictionary<int, List<PlayerScoreRecord>> _playersByGame;

        private SongHistoryRecords(
            Dictionary<HashWrapper, List<GameRecord>> gamesBySong,
            Dictionary<int, List<PlayerScoreRecord>> playersByGame)
        {
            _gamesBySong = gamesBySong;
            _playersByGame = playersByGame;
        }

        internal static SongHistoryRecords Load()
        {
            var games = ScoreContainer.GetAllGameRecords();
            var players = ScoreContainer.GetAllPlayerScoreRecords();
            return new SongHistoryRecords(
                gamesBySong: Group(games, game => HashWrapper.Create(game.SongChecksum)),
                playersByGame: Group(players, player => player.GameRecordId));
        }

        private static Dictionary<TKey, List<TRecord>> Group<TRecord, TKey>(
            IEnumerable<TRecord> records,
            Func<TRecord, TKey> keySelector)
        {
            return records?.GroupBy(keySelector).ToDictionary(group => group.Key, group => group.ToList())
                ?? new Dictionary<TKey, List<TRecord>>();
        }

        internal bool HasHistory(HashWrapper song) => _gamesBySong.ContainsKey(song);

        internal IEnumerable<ViewType> RowsFor(HashWrapper song)
        {
            if (!_gamesBySong.TryGetValue(song, out var games))
            {
                yield break;
            }

            DateTime? previousDate = null;
            foreach (var game in games)
            {
                var date = game.Date.Date;
                if (date != previousDate)
                {
                    previousDate = date;
                    yield return new CategoryViewType(date.ToShortDateString());
                }

                _playersByGame.TryGetValue(game.Id, out var players);
                yield return new ReplayViewType(game, players);
            }
        }
    }
}
