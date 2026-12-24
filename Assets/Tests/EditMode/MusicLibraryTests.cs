using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core.Song;

namespace YARG.Tests.EditMode
{
    public class MusicLibraryTests
    {
        private const BindingFlags STATIC = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly Dictionary<FieldInfo, object> _oldPlaylistState = new();
        private Type _container;
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _container = Production("YARG.Playlists.PlaylistContainer");
            foreach (var field in _container.GetFields(STATIC).Where(field => !field.IsLiteral))
            {
                _oldPlaylistState.Add(field, field.GetValue(null));
            }

            var playlists = _container.GetField("_playlists", STATIC);
            playlists.SetValue(null, Activator.CreateInstance(playlists.FieldType));

            _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _container.GetProperty("PlaylistDirectory").SetValue(null, _directory);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var (field, value) in _oldPlaylistState)
            {
                if (!field.IsInitOnly)
                {
                    field.SetValue(null, value);
                }
            }
            _oldPlaylistState.Clear();
            Directory.Delete(_directory, recursive: true);
        }

        [TestCase("artist: \"")]
        [TestCase("artist:\"")]
        [TestCase("artist: \"\"")]
        [TestCase("fivelanedrums:")]
        public void UnfinishedOrUnmatchedSearchDoesNotThrow(string query)
        {
            Assert.DoesNotThrow(() => Search(query));
        }

        [Test]
        public void EmptyQuotesDoNotFilter()
        {
            Assert.That(Search("artist: \"\""), Is.EqualTo(Search("artist:")));
        }

        [TestCase("the afterparty", "the afterpartyy", true)]
        [TestCase("the afterparty", "the afterpart", true)]
        [TestCase("the afterparty", "the afterparty and more words", false)]
        public void SearchToleratesTyposLongerThanTheTitle(string title, string query, bool expected)
        {
            var method = Production("YARG.Song.SongSearching").GetMethod("IsAboveFuzzyThreshold", STATIC);

            Assert.That(method.Invoke(null, new object[] { title, query }), Is.EqualTo(expected));
        }

        [Test]
        public void ScoreSortsAcceptIdenticalSongs()
        {
            var method = Production("YARG.Song.SongContainer").GetMethod("InsertSorted", STATIC);
            var songs = new List<SongEntry> { null };

            method.Invoke(null, new object[] { songs, null, Comparer<SongEntry>.Create((_, _) => 0) });

            Assert.That(songs, Has.Count.EqualTo(2));
        }

        [Test]
        public void PlaylistKeepsTheFileItWasLoadedFrom()
        {
            var playlist = Invoke("CreatePlaylist", "Road Trip");
            string shared = Path.Combine(_directory, "from a friend.json");
            File.Move(Directory.GetFiles(_directory).Single(), shared);

            playlist = Invoke("LoadPlaylist", shared);
            Invoke("SavePlaylist", playlist);
            Assert.That(Directory.GetFiles(_directory), Is.EqualTo(new[] { shared }));

            Invoke("DeletePlaylist", playlist);
            Assert.That(Directory.GetFiles(_directory), Is.Empty);
        }

        private static Array Search(string query)
        {
            var search = Activator.CreateInstance(Production("YARG.Song.SongSearching"));
            var sort = Enum.Parse(Production("YARG.Song.SortAttribute"), "Name");
            return (Array) search.GetType().GetMethod("Search").Invoke(search, new[] { query, sort });
        }

        private object Invoke(string method, object argument)
        {
            return _container.GetMethod(method, STATIC).Invoke(null, new[] { argument });
        }

        private static Type Production(string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(name))
                .First(type => type != null);
        }
    }
}
