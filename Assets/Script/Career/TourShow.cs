using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Settings.Customization;

namespace YARG.Career
{
    public enum CareerCompletionMode
    {
        SingleSong = 0,
        ShowSetlist = 1,
        TourSetlist = 2,
    }

    // Also reads the names nightly builds wrote
    public class CareerCompletionModeConverter : StringEnumConverter
    {
        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            return reader.Value switch
            {
                "FullTierPlaylist"   => CareerCompletionMode.ShowSetlist,
                "FullCareerPlaylist" => CareerCompletionMode.TourSetlist,
                _                    => base.ReadJson(reader, objectType, existingValue, serializer),
            };
        }
    }

    public enum UnlockType
    {
        StarCount,
        CompletionCount,
        // Unlocks on the save's total fans, whichever shows they came from, so several shows can be open at
        // once.
        FanCount,
    }

    public enum CompletionBonusType
    {
        None,
        Image,
        Sound,
        Video,
    }

    // TODO: Move this to an appropriate location in YARG.Venue
    public enum VenueSize
    {
        NotSpecified,
        Starter,
        Small,
        Medium,
        Large,
        Epic
    }

    public class TourShow
    {
        public string       Name;
        public Guid         Id;
        public string       Description;
        public CareerSong[] Songs;
        public string       CustomUnlockText;
        public string       BackgroundImage;
        public string       CompletionBonusText;
        [JsonConverter(typeof(StringEnumConverter))]
        public CompletionBonusType CompletionBonus;
        [JsonConverter(typeof(JsonFileInfoConverter))]
        public FileInfo            MediaFilename;
        [JsonConverter(typeof(StringEnumConverter))]
        public VenueSize           VenueSize;
        public string              VenueHint;

        [JsonConverter(typeof(StringEnumConverter))]
        public UnlockType          UnlockType;
        public int                 UnlockCriteria;

        // ShowSetlist: played as one full set (see CareerFullSet). TourSetlist is not supported yet: such a
        // show is played song by song.
        [JsonConverter(typeof(CareerCompletionModeConverter))]
        public CareerCompletionMode CompletionMode;

        // Bonus is not counted towards other show unlocks
        public bool IsBonus;

        // Flavor text only.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string City;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string VenueName;

        // Show rules (see TourShowRules), for the play only: modifiers every player gets on top of their
        // own, and the slowest song speed allowed, in percent.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        [JsonConverter(typeof(StringEnumConverter))]
        public Modifier? ForcedModifiers;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? MinSongSpeed;

        // The songs' titles and artists stay hidden until they have been played.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool Mystery;

        // Make your own setlist: the players pick this many of the show's songs, and the show is complete
        // after that many. Null: all.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? SetlistSize;

        // The average stars over the set that reveal and play the show's encore songs. Null: no encore.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float? EncoreMinStars;

        // Songs played in place of its own (retail mode) and its user picks must fit. Null: no theme.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public TourShowTheme Theme;

        // This many more songs, each picked by the players from their library when they play it. Each is a
        // CareerSong slot (IsUserPick) after the show's own songs, made at load and never saved.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? UserPicks;

        public const int MAX_USER_PICKS = 20;

        // The show this one was added after, in a tour the players build (see CareerCustomTours).
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Guid? ParentId;

        /// <summary>Makes the user-pick slots match <see cref="UserPicks"/>.</summary>
        public void RefreshUserPicks()
        {
            var own = (Songs ?? Array.Empty<CareerSong>()).Where(song => song is not null && !song.IsUserPick).ToList();
            var count = Math.Clamp(UserPicks ?? 0, 0, MAX_USER_PICKS);
            for (var i = 0; i < count; i++)
            {
                own.Add(new CareerSong
                {
                    Id = UserPickId(Id, i),
                    Identifier = CareerSongIdentifier.UserPick,
                    Parent = this,
                });
            }

            Songs = own.ToArray();
        }

        /// <summary>The stable Id of a show's user-pick slot, so its progress stays linked.</summary>
        public static Guid UserPickId(Guid showId, int index)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            return new Guid(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes($"{showId}/user-pick/{index}")));
        }

        // User-pick slots are not content: they are left out of the saved file and made again on load.
        private CareerSong[] _savedSongs;

        [OnSerializing]
        private void OnSerializing(StreamingContext context)
        {
            _savedSongs = Songs;
            Songs = Songs?.Where(song => song is not null && !song.IsUserPick).ToArray();
        }

        [OnSerialized]
        private void OnSerialized(StreamingContext context)
        {
            Songs = _savedSongs;
            _savedSongs = null;
        }

        [OnDeserialized]
        private void OnDeserialized(StreamingContext context)
        {
            RefreshUserPicks();

            if (Id == Guid.Empty)
            {
                YargLogger.LogFormatError(
                    "TourShow: missing stable Id in content for show '{0}'. Career progress will not be able to track this show.",
                    Name);
            }
        }

        public TourShow()
        {
        }

        public TourShow(TourShow other)
        {
            Name = other.Name;
            Id = Guid.NewGuid();
            Description = other.Description;

            if (other.Songs != null)
            {
                Songs = other.Songs.Where(song => !song.IsUserPick)
                    .Select(song => new CareerSong(song) { Parent = this }).ToArray();
            }
            else
            {
                Songs = Array.Empty<CareerSong>();
            }

            BackgroundImage = other.BackgroundImage;
            CustomUnlockText = other.CustomUnlockText;
            CompletionBonusText = other.CompletionBonusText;
            CompletionBonus = other.CompletionBonus;
            MediaFilename = other.MediaFilename == null ? null : new FileInfo(other.MediaFilename.Name);
            VenueSize = other.VenueSize;
            VenueHint = other.VenueHint;
            UnlockType = other.UnlockType;
            UnlockCriteria = other.UnlockCriteria;
            CompletionMode = other.CompletionMode;
            IsBonus = other.IsBonus;
            City = other.City;
            VenueName = other.VenueName;
            ForcedModifiers = other.ForcedModifiers;
            MinSongSpeed = other.MinSongSpeed;
            Mystery = other.Mystery;
            SetlistSize = other.SetlistSize;
            EncoreMinStars = other.EncoreMinStars;
            Theme = other.Theme is null ? null : new TourShowTheme(other.Theme);
            UserPicks = other.UserPicks;
            ParentId = other.ParentId;

            // The copy's slots belong to its own Id.
            RefreshUserPicks();
        }

        public void AddSong(CareerSong song)
        {
            if (song == null) return;
            song.Parent = this;
            var list = Songs != null ? new List<CareerSong>(Songs) : new List<CareerSong>();

            // The show's own songs come before its user picks.
            var firstPick = list.FindIndex(existing => existing.IsUserPick);
            list.Insert(firstPick < 0 ? list.Count : firstPick, song);
            Songs = list.ToArray();
        }

        public void InsertSong(int index, CareerSong song)
        {
            if (song == null) return;
            song.Parent = this;
            var list = Songs != null ? new List<CareerSong>(Songs) : new List<CareerSong>();
            if (index < 0) index = 0;
            if (index > list.Count) index = list.Count;
            list.Insert(index, song);
            Songs = list.ToArray();
        }

        public bool RemoveSong(CareerSong song)
        {
            if (Songs == null) return false;
            var list = new List<CareerSong>(Songs);
            bool removed = list.Remove(song);
            if (removed)
            {
                Songs = list.ToArray();
            }
            return removed;
        }

        public void RemoveSongAt(int index)
        {
            if (Songs == null || index < 0 || index >= Songs.Length) return;
            var list = new List<CareerSong>(Songs);
            list.RemoveAt(index);
            Songs = list.ToArray();
        }

        public void MoveSong(int fromIndex, int toIndex)
        {
            if (Songs == null || fromIndex < 0 || fromIndex >= Songs.Length || toIndex < 0 || toIndex >= Songs.Length || fromIndex == toIndex)
                return;

            var list = new List<CareerSong>(Songs);
            var song = list[fromIndex];
            list.RemoveAt(fromIndex);
            list.Insert(toIndex, song);
            Songs = list.ToArray();
        }

        public override string ToString()
        {
            return $"TourShow: {Name}";
        }

        public void RefreshSongEntries()
        {
            foreach (var song in Songs)
            {
                song.RefreshSongEntry();
            }

            foreach (var song in Theme?.Songs ?? Array.Empty<CareerSong>())
            {
                song?.RefreshSongEntry();
            }
        }
    }
}