using System;
using System.Collections.Generic;

namespace YARG.Career
{
    public partial class CareerPreset
    {
        public static CareerPreset YargRock = YargRockCareer();
        public static CareerPreset YargSetlistPop = YargSetlistPopCareer();
        public static CareerPreset YargSetlistBass = YargSetlistBassCareer();
        public static CareerPreset YargSetlistDrums = YargSetlistDrumsCareer();
        public static CareerPreset YargSetlistGuitar = YargSetlistGuitarCareer();
        public static CareerPreset YargSetlistKeys = YargSetlistKeysCareer();
        public static CareerPreset YargSetlistVocals = YargSetlistVocalsCareer();

        public static readonly List<CareerPreset> Defaults = new()
        {
            YargRock,
            YargSetlistPop,
            YargSetlistBass,
            YargSetlistDrums,
            YargSetlistGuitar,
            YargSetlistKeys,
            YargSetlistVocals
        };

        private static CareerPreset YargRockCareer()
        {
            // Playing in the Backyard [63d49407-e0c0-4d95-9ba1-c1dae2539d52] - 5 charted song(s)
            CareerSong[] tierPlayingintheBackyard = new[]
            {
                new CareerSong(Guid.Parse("a1a97c1d-19ea-48b4-aa2d-8e0bb69c9992")), // Jets Overhead - No Nations
                new CareerSong(Guid.Parse("c0fddcf4-deeb-4b98-8d00-0b98f0ff3882")), // TrackTribe - Guess I'll Never Know
                new CareerSong(Guid.Parse("a1474ea6-ce86-4a86-85c4-8fb596dd8285")), // Jonathan Coulton - Square Things
                new CareerSong(Guid.Parse("bbc23ee6-4336-4fb5-990e-e03a9841bb8c")), // Marta Vega - Oxygen
                new CareerSong(Guid.Parse("dca3cc66-f65d-4709-bcda-eb5250c2e4b7")), // Used to Be Valentines - Beverly
            };

            // Getting in the Groove [03379ab7-ef23-4b4b-bcb7-bdf7a2a7fa46] - 5 charted song(s)
            CareerSong[] tierGettingintheGroove = new[]
            {
                new CareerSong(Guid.Parse("4420cda8-b7cd-4f81-a104-3a587ea823ed")), // JW Francis - John, Take Me with You
                new CareerSong(Guid.Parse("d21e5db8-e372-42bf-bbcb-9fb8a0c74462")), // Davvn - Third Degree
                new CareerSong(Guid.Parse("35e9770e-ac25-4339-8ae7-c6abcf89156c")), // Troubled Minds - Buds
                new CareerSong(Guid.Parse("ef6121fa-9aee-4b96-a644-16fba205d4c8")), // Tilly Louise - Join the Club
                new CareerSong(Guid.Parse("06a92c7e-b1db-4159-9471-7c3bc6505155")), // The Covasettes - Duvet Thief
            };

            // Garage Band [c9dac449-746e-47b4-8c6b-2bde9c91accf] - 5 charted song(s)
            CareerSong[] tierGarageBand = new[]
            {
                new CareerSong(Guid.Parse("56390e0b-debb-4743-a1ba-0e8a401af492")), // Last Dinosaurs - Eleven
                new CareerSong(Guid.Parse("2c69588b-c01d-4df9-ac7f-1dc0fe5884a1")), // King Gizzard and the Lizard Wizard - Plastic Boogie
                new CareerSong(Guid.Parse("ece8093f-07f3-49ea-9111-efe6776c67c2")), // Vessel - Overdrive
                new CareerSong(Guid.Parse("815e8f4d-6568-437a-86e4-cef5e3ab3f95")), // Nine Inch Nails - Discipline
                new CareerSong(Guid.Parse("9e3f47e3-7d12-4399-8a48-3e47155b6c15")), // Bob Kulick and David Glen Eisley - Sweet Victory
            };

            // Rocking Harder [a6b45312-67b0-40ba-8326-81045d55acfc] - 5 charted song(s)
            CareerSong[] tierRockingHarder = new[]
            {
                new CareerSong(Guid.Parse("e1cdf591-ab4f-4f7f-944f-4874e50d774d")), // Adamic - All of a Sudden
                new CareerSong(Guid.Parse("783e6fa5-2d5f-4a8c-8004-3172830d7f8e")), // Another One Down! - Exeter
                new CareerSong(Guid.Parse("3e7849c4-bac4-4749-bfca-e5ccb349bef9")), // Thousand Thoughts - Circles
                new CareerSong(Guid.Parse("7544dbdb-4eda-4a77-8e59-bb6c235504cb")), // Carter Vail - I Don't Wanna Talk
                new CareerSong(Guid.Parse("8d3137f4-373a-413d-940c-dc0b2338c1ac")), // NateWantsToBattle - To Let Go
            };

            // Cathedral Concert [182ab228-5109-4e7c-a299-b8a6b43d712a] - 5 charted song(s)
            CareerSong[] tierCathedralConcert = new[]
            {
                new CareerSong(Guid.Parse("bfced079-86df-4720-b7ae-c98f3508120b")), // Telethon - Positively Clark Street
                new CareerSong(Guid.Parse("42d0e0f8-7767-4148-8cfc-1b5eb2c529d6")), // Saturdays at Your Place - Eat Me Alive
                new CareerSong(Guid.Parse("abe11359-0565-4b39-85de-221d06c0cba4")), // Good Kid - Nomu
                new CareerSong(Guid.Parse("5a69ed2c-da43-45e8-9551-c6f218a5ac05")), // Kingseeker - Butterflies
                new CareerSong(Guid.Parse("05a9f3fc-64d6-41f4-9289-e75299254e74")), // Gnarlemagne - Ain't Askin for Much
            };

            // Soaring Higher [3ffd5ec0-8f57-449d-a8e3-f6f3f5c9badf] - 5 charted song(s)
            CareerSong[] tierSoaringHigher = new[]
            {
                new CareerSong(Guid.Parse("af0b1b71-10ca-493e-99c3-6256633340f3")), // RinRin - The Game
                new CareerSong(Guid.Parse("c0d6bd2c-b49a-4464-bb43-3de18fef6366")), // Luminism - Poser
                new CareerSong(Guid.Parse("baa78ac2-9f45-408a-8b9b-e19bd1219e3e")), // Palette Knife - Avatar the Last Cakebender
                new CareerSong(Guid.Parse("99d7b85c-306c-4376-a363-7ec682ed5aa3")), // Surefire - Salt the Wound
                new CareerSong(Guid.Parse("a370639a-64b9-4f4f-a054-07754a8632a2")), // Atomic Guava - Cowboy Tanaka
            };

            // Festival Frenzy [fabf9ded-d2b7-4497-b0cc-18a6d6cc6110] - 5 charted song(s)
            CareerSong[] tierFestivalFrenzy = new[]
            {
                new CareerSong(Guid.Parse("1f36bed1-8e79-40fc-aabb-bce036b03903")), // Auris - They Call
                new CareerSong(Guid.Parse("ffcd4b9a-c0a2-4546-94a6-5bf60c035a19")), // Vera Kay - Alibi
                new CareerSong(Guid.Parse("ebc88cb0-88ec-4797-8181-42f31231beb4")), // Jim's Big Ego - Stress
                new CareerSong(Guid.Parse("5c3161e9-099b-446e-985b-d93d90279ab4")), // Frostbitt - 106
                new CareerSong(Guid.Parse("395b26a6-9f7a-4f81-9005-1b16d3ce65f9")), // Space Weather - Dancing Demons
            };

            // Pinnacle of Performance [9e92ced4-7d7f-405f-a8ca-2f3095f00e1b] - 5 charted song(s)
            CareerSong[] tierPinnacleofPerformance = new[]
            {
                new CareerSong(Guid.Parse("9647a6b9-7cd4-48f2-b5f7-42da96d156c6")), // Blight Town - Al Gore Rhythm
                new CareerSong(Guid.Parse("f6a4fa3b-518b-41b7-a46a-7e7dda58b7cc")), // Groundlift - Bottleneck
                new CareerSong(Guid.Parse("5c13bf2c-7830-43df-a64e-d8529d418722")), // Four Year Strong - We All Float Down Here
                new CareerSong(Guid.Parse("0b1e8054-65f6-4db3-81b4-ed30b8030609")), // Prototype - Synthespian
                new CareerSong(Guid.Parse("43ea77fb-adcf-470e-873d-0b88ce386a0e")), // Krilloan - Emperor Rising
            };

            CareerTier[] tiers =
            {
                new()
                {
                    Id = new Guid("63d49407-e0c0-4d95-9ba1-c1dae2539d52"),
                    Name = "Playing in the Backyard",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 0,
                    Songs = tierPlayingintheBackyard,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("03379ab7-ef23-4b4b-bcb7-bdf7a2a7fa46"),
                    Name = "Getting in the Groove",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 18,
                    Songs = tierGettingintheGroove,
                    CustomUnlockText = "Getting the hang of it? Now you can start cranking up the energy. You're sure to impress your acquaintances with faster and more intricate songs.",
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("c9dac449-746e-47b4-8c6b-2bde9c91accf"),
                    Name = "Garage Band",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 36,
                    Songs = tierGarageBand,
                    CustomUnlockText = "Think you can make it as a band? The club in your area has a large garage where up-and-coming acts play shows on the regular. Sign up for a gig and see what you've got!",
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("a6b45312-67b0-40ba-8326-81045d55acfc"),
                    Name = "Rocking Harder",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 54,
                    Songs = tierRockingHarder,
                    CustomUnlockText = "Seems like the local patronage has taken a interest to you. Now that you've got the experience, it's time to captivate the crowd with your harder-hitting songs! Get the word out there.",
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("182ab228-5109-4e7c-a299-b8a6b43d712a"),
                    Name = "Cathedral Concert",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 72,
                    Songs = tierCathedralConcert,
                    CustomUnlockText = "You've booked a church for your next gig? That's wild. But with a larger space for a crowd, your range of influence ever grows. Bless these lands with your music!",
                    VenueHint = "Venue/Church",
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("3ffd5ec0-8f57-449d-a8e3-f6f3f5c9badf"),
                    Name = "Soaring Higher",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 90,
                    Songs = tierSoaringHigher,
                    CustomUnlockText = "In a place where acts can give you wings, your band can take the jump and ascend ever higher! Serenade the crowd with soaring melodies and complex progressions, and take the next step towards stardom.",
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("fabf9ded-d2b7-4497-b0cc-18a6d6cc6110"),
                    Name = "Festival Frenzy",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 108,
                    Songs = tierFestivalFrenzy,
                    CustomUnlockText = "You're finally here: the grand music festival, localized entirely within your city! So many bands take turns fighting for attention over a wave of visitors from all over the area. Make a name for yourself!",
                    VenueHint = "Venue/OutdoorConcert",
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("9e92ced4-7d7f-405f-a8ca-2f3095f00e1b"),
                    Name = "Pinnacle of Performance",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 126,
                    Songs = tierPinnacleofPerformance,
                    CustomUnlockText = "Out of all acts in the festival, your band stands out on top. You have the final set: send the crowd home with an experience they'll never forget!",
                    VenueHint = "Venue/Festival",
                    VenueSize = VenueSize.Epic,
                },
            };

            return new CareerPreset(
                new Guid("c2c77934-0958-4b25-9d15-ef4cb1fd3946"),
                "YARG Setlist 1 - Rock Group",
                "Starting a band has never been easier! Bring your friends to the YARG and begin playing the songs you've rehearsed. Even if you flub a few notes, everyone's here for a good time! (For 4-piece bands with guitar, bass, drums, vocals.)",
                null,
                "yarg",
                true,
                tiers);
        }

        private static CareerPreset YargSetlistPopCareer()
        {
            // Set 1 [49e811f3-3e81-4cbf-b04c-355613f0a01f] - 5 charted song(s)
            CareerSong[] tierSet1 = new[]
            {
                new CareerSong(Guid.Parse("a1a97c1d-19ea-48b4-aa2d-8e0bb69c9992")), // Jets Overhead - No Nations
                new CareerSong(Guid.Parse("c0fddcf4-deeb-4b98-8d00-0b98f0ff3882")), // TrackTribe - Guess I'll Never Know
                new CareerSong(Guid.Parse("f492da61-1cb4-4635-a0c7-099d3d0ea4f2")), // Alohaii - Seasons (feat. Shiki Miyoshino)
                new CareerSong(Guid.Parse("a1474ea6-ce86-4a86-85c4-8fb596dd8285")), // Jonathan Coulton - Square Things
                new CareerSong(Guid.Parse("00cf27a1-37f9-4234-80c7-d3bca9068227")), // Nana Asteria - Show Ya
            };

            // Set 2 [3af83c0b-157e-4700-bd80-560a6bb8983e] - 5 charted song(s)
            CareerSong[] tierSet2 = new[]
            {
                new CareerSong(Guid.Parse("bbc23ee6-4336-4fb5-990e-e03a9841bb8c")), // Marta Vega - Oxygen
                new CareerSong(Guid.Parse("45faef17-1e4b-4349-a907-d7b0ae0f6b95")), // Red Vox - In the Garden
                new CareerSong(Guid.Parse("359d9f75-6219-4fdf-a465-fc52767e444f")), // Portraits of Tracy - The Afterparty
                new CareerSong(Guid.Parse("b5e52cdb-914d-4a56-8e08-675920d549cd")), // Heartsick - Sadness (feat. Sapphire Noel)
                new CareerSong(Guid.Parse("06a92c7e-b1db-4159-9471-7c3bc6505155")), // The Covasettes - Duvet Thief
            };

            // Set 3 [12a75625-3f4c-4ab8-a195-5e30fdc88ef1] - 5 charted song(s)
            CareerSong[] tierSet3 = new[]
            {
                new CareerSong(Guid.Parse("2672fd8a-574e-4bd2-8429-87fe57967226")), // FIG - Splinter
                new CareerSong(Guid.Parse("815e8f4d-6568-437a-86e4-cef5e3ab3f95")), // Nine Inch Nails - Discipline
                new CareerSong(Guid.Parse("ef6121fa-9aee-4b96-a644-16fba205d4c8")), // Tilly Louise - Join the Club
                new CareerSong(Guid.Parse("94f4125f-c30a-4807-a69f-4f6b507026c8")), // WhyLucas - Oh, Krissy Baby!
                new CareerSong(Guid.Parse("9e3f47e3-7d12-4399-8a48-3e47155b6c15")), // Bob Kulick and David Glen Eisley - Sweet Victory
            };

            // Set 4 [5a1cb496-14a3-4afd-a7c6-4fc402f3dad8] - 5 charted song(s)
            CareerSong[] tierSet4 = new[]
            {
                new CareerSong(Guid.Parse("d21e5db8-e372-42bf-bbcb-9fb8a0c74462")), // Davvn - Third Degree
                new CareerSong(Guid.Parse("7544dbdb-4eda-4a77-8e59-bb6c235504cb")), // Carter Vail - I Don't Wanna Talk
                new CareerSong(Guid.Parse("c2ab2b15-edc9-40fe-9828-bd9503f4c09d")), // The Sterns - About the Author
                new CareerSong(Guid.Parse("c1b450e0-a3cc-44b0-b048-ba4550c657bf")), // Roomie - It Kills Me
                new CareerSong(Guid.Parse("8287d828-ee4e-4bc7-bfad-ea4afbfc5b12")), // Glass Beach - Bedroom Community
            };

            // Set 5 [8a8a4b64-91c8-4cf2-abc9-fb5a17cef193] - 5 charted song(s)
            CareerSong[] tierSet5 = new[]
            {
                new CareerSong(Guid.Parse("44fc0692-9d15-4cab-9156-05432ad7dc7d")), // Electric Swing Circus - Empires
                new CareerSong(Guid.Parse("35094d70-ad1f-47e7-9b97-9e8a23ac697c")), // Boom Kitty - Boom Slayer (feat. Scott Foster Harris)
                new CareerSong(Guid.Parse("7fadd9a9-347b-4134-b635-86ceac65af35")), // CircusP - Better Off Worse (feat. Flower)
                new CareerSong(Guid.Parse("dc2982c7-a72c-4fdf-8056-8813203f6264")), // Scro - Is This What You Wanted
                new CareerSong(Guid.Parse("05a9f3fc-64d6-41f4-9289-e75299254e74")), // Gnarlemagne - Ain't Askin for Much
            };

            // Set 6 [efb01f87-938d-4ea5-84d1-5aa6a29bd5aa] - 5 charted song(s)
            CareerSong[] tierSet6 = new[]
            {
                new CareerSong(Guid.Parse("065a1e09-7735-4cb2-a633-01b764c3743a")), // Prismia - Don't Look!
                new CareerSong(Guid.Parse("78496b73-17c6-434c-a8ef-7a0687fd6d91")), // Jamie Paige - I Wish That I Could Fall (feat. GUMI)
                new CareerSong(Guid.Parse("5e961740-ab28-4432-99a3-4323a00af058")), // The Vanished People - Queen of the Night
                new CareerSong(Guid.Parse("a4f4eefc-b14f-4569-b52f-98496fe5a8ef")), // Cantervice - The Masquerade
                new CareerSong(Guid.Parse("377a0226-9491-40a4-a842-753125de332b")), // RO1 - A Visitant (feat. Victor Borba)
            };

            // Set 7 [de4fbec6-0aa6-4db5-b81e-d88eb896d068] - 5 charted song(s)
            CareerSong[] tierSet7 = new[]
            {
                new CareerSong(Guid.Parse("a370639a-64b9-4f4f-a054-07754a8632a2")), // Atomic Guava - Cowboy Tanaka
                new CareerSong(Guid.Parse("baa78ac2-9f45-408a-8b9b-e19bd1219e3e")), // Palette Knife - Avatar the Last Cakebender
                new CareerSong(Guid.Parse("cca18aa1-8f23-45a3-b605-e2b6334740a7")), // Garlagan - Do
                new CareerSong(Guid.Parse("54a0e0e2-1fca-4e17-985d-0d442e93e2c1")), // Flying Raccoon Suit - Long in the Tooth
                new CareerSong(Guid.Parse("ffcd4b9a-c0a2-4546-94a6-5bf60c035a19")), // Vera Kay - Alibi
            };

            // Set 8 [a043421f-239a-400b-a406-863c98baae00] - 5 charted song(s)
            CareerSong[] tierSet8 = new[]
            {
                new CareerSong(Guid.Parse("15d01f78-486a-4324-aa1d-593e1378c653")), // Creo - 322
                new CareerSong(Guid.Parse("6119a336-1d5b-40ea-a5ff-fbddcc14c4f3")), // LilDeuceDeuce - Everybody Do the Flop
                new CareerSong(Guid.Parse("27c78069-f30f-4767-bb74-d22683c0a2ae")), // Tanger - Strangers Once Again (feat. Treb and Ofir Takabov)
                new CareerSong(Guid.Parse("7ad055cd-84df-496a-9c01-49a1f494b879")), // InVerSe - Blue (feat. Miori Celesta)
                new CareerSong(Guid.Parse("0155ec33-35c8-4a4f-b415-e4b26870e474")), // Bitbreaker - God Only Knows (feat. Kasane Teto)
            };

            // Career Finale [eb6f2b20-6c49-42c7-a2c0-75fad894b74b] - 1 charted song(s)
            CareerSong[] tierCareerFinale = new[]
            {
                new CareerSong(Guid.Parse("c9dbf81a-5cf1-4883-9f42-5b60d5f96d83")), // TODO: Censored until January 1st
            };

            CareerTier[] tiers =
            {
                new()
                {
                    Id = new Guid("49e811f3-3e81-4cbf-b04c-355613f0a01f"),
                    Name = "Set 1",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 0,
                    Songs = tierSet1,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("3af83c0b-157e-4700-bd80-560a6bb8983e"),
                    Name = "Set 2",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 18,
                    Songs = tierSet2,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("12a75625-3f4c-4ab8-a195-5e30fdc88ef1"),
                    Name = "Set 3",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 36,
                    Songs = tierSet3,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("5a1cb496-14a3-4afd-a7c6-4fc402f3dad8"),
                    Name = "Set 4",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 54,
                    Songs = tierSet4,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("8a8a4b64-91c8-4cf2-abc9-fb5a17cef193"),
                    Name = "Set 5",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 72,
                    Songs = tierSet5,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("efb01f87-938d-4ea5-84d1-5aa6a29bd5aa"),
                    Name = "Set 6",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 90,
                    Songs = tierSet6,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("de4fbec6-0aa6-4db5-b81e-d88eb896d068"),
                    Name = "Set 7",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 108,
                    Songs = tierSet7,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("a043421f-239a-400b-a406-863c98baae00"),
                    Name = "Set 8",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 126,
                    Songs = tierSet8,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("eb6f2b20-6c49-42c7-a2c0-75fad894b74b"),
                    Name = "Career Finale",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 144,
                    Songs = tierCareerFinale,
                    VenueSize = VenueSize.Epic,
                },
            };

            return new CareerPreset(
                new Guid("d3aec720-e721-40b3-baa9-3810ced4a83b"),
                "YARG Setlist 1 - Pop Group",
                "So you wanna be a pop star. Get to it! (For 5-piece bands with guitar, bass, drums, pro keys, and vocals.)",
                null,
                "yarg",
                true,
                tiers);
        }

        private static CareerPreset YargSetlistBassCareer()
        {
            // Set 1 [327ad36f-d80e-43f8-bc25-abcf6c588555] - 5 charted song(s)
            CareerSong[] tierSet1 = new[]
            {
                new CareerSong(Guid.Parse("a1a97c1d-19ea-48b4-aa2d-8e0bb69c9992")), // Jets Overhead - No Nations
                new CareerSong(Guid.Parse("a1474ea6-ce86-4a86-85c4-8fb596dd8285")), // Jonathan Coulton - Square Things
                new CareerSong(Guid.Parse("44fc0692-9d15-4cab-9156-05432ad7dc7d")), // Electric Swing Circus - Empires
                new CareerSong(Guid.Parse("dc2982c7-a72c-4fdf-8056-8813203f6264")), // Scro - Is This What You Wanted
                new CareerSong(Guid.Parse("9e3f47e3-7d12-4399-8a48-3e47155b6c15")), // Bob Kulick and David Glen Eisley - Sweet Victory
            };

            // Set 2 [b71593d6-d231-4cc8-9841-6ce4acedc426] - 5 charted song(s)
            CareerSong[] tierSet2 = new[]
            {
                new CareerSong(Guid.Parse("d21e5db8-e372-42bf-bbcb-9fb8a0c74462")), // Davvn - Third Degree
                new CareerSong(Guid.Parse("bbc23ee6-4336-4fb5-990e-e03a9841bb8c")), // Marta Vega - Oxygen
                new CareerSong(Guid.Parse("35e9770e-ac25-4339-8ae7-c6abcf89156c")), // Troubled Minds - Buds
                new CareerSong(Guid.Parse("6c379b52-b62a-4882-b07d-ed80ec630d51")), // See You at Rogers - Choked Up
                new CareerSong(Guid.Parse("7eb17eb8-6379-48f4-a60d-ae61b17571b9")), // The Gang - We Are the Gang
            };

            // Set 3 [1215c559-ffd4-4966-af0e-69479e03516e] - 5 charted song(s)
            CareerSong[] tierSet3 = new[]
            {
                new CareerSong(Guid.Parse("45faef17-1e4b-4349-a907-d7b0ae0f6b95")), // Red Vox - In the Garden
                new CareerSong(Guid.Parse("56390e0b-debb-4743-a1ba-0e8a401af492")), // Last Dinosaurs - Eleven
                new CareerSong(Guid.Parse("ef6121fa-9aee-4b96-a644-16fba205d4c8")), // Tilly Louise - Join the Club
                new CareerSong(Guid.Parse("06a92c7e-b1db-4159-9471-7c3bc6505155")), // The Covasettes - Duvet Thief
                new CareerSong(Guid.Parse("b529d933-90cb-4f3b-86ea-50134948344e")), // State Champs - Secrets
            };

            // Set 4 [18f03568-9ce6-4ba4-8045-e521ddd86dd9] - 5 charted song(s)
            CareerSong[] tierSet4 = new[]
            {
                new CareerSong(Guid.Parse("c2ab2b15-edc9-40fe-9828-bd9503f4c09d")), // The Sterns - About the Author
                new CareerSong(Guid.Parse("c1b450e0-a3cc-44b0-b048-ba4550c657bf")), // Roomie - It Kills Me
                new CareerSong(Guid.Parse("7fadd9a9-347b-4134-b635-86ceac65af35")), // CircusP - Better Off Worse (feat. Flower)
                new CareerSong(Guid.Parse("eb0354b7-7687-4ea1-a9ab-f04fcaa3530f")), // Lemon Demon - Fine
                new CareerSong(Guid.Parse("05a9f3fc-64d6-41f4-9289-e75299254e74")), // Gnarlemagne - Ain't Askin for Much
            };

            // Set 5 [a51b88f7-bb6d-4826-b547-f62c0391aed5] - 5 charted song(s)
            CareerSong[] tierSet5 = new[]
            {
                new CareerSong(Guid.Parse("ffcd4b9a-c0a2-4546-94a6-5bf60c035a19")), // Vera Kay - Alibi
                new CareerSong(Guid.Parse("7544dbdb-4eda-4a77-8e59-bb6c235504cb")), // Carter Vail - I Don't Wanna Talk
                new CareerSong(Guid.Parse("3e7849c4-bac4-4749-bfca-e5ccb349bef9")), // Thousand Thoughts - Circles
                new CareerSong(Guid.Parse("8865327b-6f77-46ab-beba-f511db7cf3a0")), // Thanks! I Hate It - Participation Trophy Wife
                new CareerSong(Guid.Parse("8287d828-ee4e-4bc7-bfad-ea4afbfc5b12")), // Glass Beach - Bedroom Community
            };

            // Set 6 [02c5bb3a-b06b-4ca0-9f3f-d5b034c1b026] - 5 charted song(s)
            CareerSong[] tierSet6 = new[]
            {
                new CareerSong(Guid.Parse("27c78069-f30f-4767-bb74-d22683c0a2ae")), // Tanger - Strangers Once Again (feat. Treb and Ofir Takabov)
                new CareerSong(Guid.Parse("4f2ccdfb-4916-4333-a3cc-a948e639c7fb")), // JubyPhonic - Oopsie Daisy
                new CareerSong(Guid.Parse("35094d70-ad1f-47e7-9b97-9e8a23ac697c")), // Boom Kitty - Boom Slayer (feat. Scott Foster Harris)
                new CareerSong(Guid.Parse("8d3137f4-373a-413d-940c-dc0b2338c1ac")), // NateWantsToBattle - To Let Go
                new CareerSong(Guid.Parse("2c69588b-c01d-4df9-ac7f-1dc0fe5884a1")), // King Gizzard and the Lizard Wizard - Plastic Boogie
            };

            // Set 7 [e738bcc6-b8fb-4c98-b4cf-6bbdaf41264a] - 5 charted song(s)
            CareerSong[] tierSet7 = new[]
            {
                new CareerSong(Guid.Parse("783e6fa5-2d5f-4a8c-8004-3172830d7f8e")), // Another One Down! - Exeter
                new CareerSong(Guid.Parse("5e961740-ab28-4432-99a3-4323a00af058")), // The Vanished People - Queen of the Night
                new CareerSong(Guid.Parse("1fb2ce9a-4f52-40e6-8a23-df02b6136308")), // Frantic Memories - Song of November
                new CareerSong(Guid.Parse("cca18aa1-8f23-45a3-b605-e2b6334740a7")), // Garlagan - Do
                new CareerSong(Guid.Parse("96f805fb-379e-4388-a3d8-d277ac0126a6")), // Hadson - Human God
            };

            // Set 8 [911ece9a-0a17-4525-b563-a0745eb854e6] - 5 charted song(s)
            CareerSong[] tierSet8 = new[]
            {
                new CareerSong(Guid.Parse("5c13bf2c-7830-43df-a64e-d8529d418722")), // Four Year Strong - We All Float Down Here
                new CareerSong(Guid.Parse("a4f4eefc-b14f-4569-b52f-98496fe5a8ef")), // Cantervice - The Masquerade
                new CareerSong(Guid.Parse("1f36bed1-8e79-40fc-aabb-bce036b03903")), // Auris - They Call
                new CareerSong(Guid.Parse("0155ec33-35c8-4a4f-b415-e4b26870e474")), // Bitbreaker - God Only Knows (feat. Kasane Teto)
                new CareerSong(Guid.Parse("ebc88cb0-88ec-4797-8181-42f31231beb4")), // Jim's Big Ego - Stress
            };

            // Career Finale [87755b63-3e28-4504-b098-aa232b951641] - 1 charted song(s)
            CareerSong[] tierCareerFinale = new[]
            {
                new CareerSong(Guid.Parse("f6a4fa3b-518b-41b7-a46a-7e7dda58b7cc")), // Groundlift - Bottleneck
            };

            CareerTier[] tiers =
            {
                new()
                {
                    Id = new Guid("327ad36f-d80e-43f8-bc25-abcf6c588555"),
                    Name = "Set 1",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 0,
                    Songs = tierSet1,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("b71593d6-d231-4cc8-9841-6ce4acedc426"),
                    Name = "Set 2",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 18,
                    Songs = tierSet2,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("1215c559-ffd4-4966-af0e-69479e03516e"),
                    Name = "Set 3",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 36,
                    Songs = tierSet3,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("18f03568-9ce6-4ba4-8045-e521ddd86dd9"),
                    Name = "Set 4",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 54,
                    Songs = tierSet4,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("a51b88f7-bb6d-4826-b547-f62c0391aed5"),
                    Name = "Set 5",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 72,
                    Songs = tierSet5,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("02c5bb3a-b06b-4ca0-9f3f-d5b034c1b026"),
                    Name = "Set 6",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 90,
                    Songs = tierSet6,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("e738bcc6-b8fb-4c98-b4cf-6bbdaf41264a"),
                    Name = "Set 7",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 108,
                    Songs = tierSet7,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("911ece9a-0a17-4525-b563-a0745eb854e6"),
                    Name = "Set 8",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 126,
                    Songs = tierSet8,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("87755b63-3e28-4504-b098-aa232b951641"),
                    Name = "Career Finale",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 144,
                    Songs = tierCareerFinale,
                    VenueSize = VenueSize.Epic,
                },
            };

            return new CareerPreset(
                new Guid("e6dfa05d-7626-4f7e-aa3c-3a221a4710c7"),
                "YARG Setlist 1 - Bass Career",
                "Give your band the much-needed support of a steady bassist! Featuring songs from YARG Setlist 1.",
                null,
                "yarg",
                true,
                tiers);
        }

        private static CareerPreset YargSetlistDrumsCareer()
        {
            // Set 1 [40415935-072e-43c9-8e83-2e1f31f678c7] - 5 charted song(s)
            CareerSong[] tierSet1 = new[]
            {
                new CareerSong(Guid.Parse("a1a97c1d-19ea-48b4-aa2d-8e0bb69c9992")), // Jets Overhead - No Nations
                new CareerSong(Guid.Parse("a1474ea6-ce86-4a86-85c4-8fb596dd8285")), // Jonathan Coulton - Square Things
                new CareerSong(Guid.Parse("78496b73-17c6-434c-a8ef-7a0687fd6d91")), // Jamie Paige - I Wish That I Could Fall (feat. GUMI)
                new CareerSong(Guid.Parse("2c69588b-c01d-4df9-ac7f-1dc0fe5884a1")), // King Gizzard and the Lizard Wizard - Plastic Boogie
                new CareerSong(Guid.Parse("7eb17eb8-6379-48f4-a60d-ae61b17571b9")), // The Gang - We Are the Gang
            };

            // Set 2 [1eaa070a-3c99-4af8-8023-bc0c0a40c855] - 5 charted song(s)
            CareerSong[] tierSet2 = new[]
            {
                new CareerSong(Guid.Parse("bbc23ee6-4336-4fb5-990e-e03a9841bb8c")), // Marta Vega - Oxygen
                new CareerSong(Guid.Parse("bfced079-86df-4720-b7ae-c98f3508120b")), // Telethon - Positively Clark Street
                new CareerSong(Guid.Parse("11ffcf43-64a5-4caf-9986-d53b78d73e3e")), // bottom bunk - pizza rolls
                new CareerSong(Guid.Parse("c2ab2b15-edc9-40fe-9828-bd9503f4c09d")), // The Sterns - About the Author
                new CareerSong(Guid.Parse("9e3f47e3-7d12-4399-8a48-3e47155b6c15")), // Bob Kulick and David Glen Eisley - Sweet Victory
            };

            // Set 3 [6fa180b7-1425-435c-bcbc-7115a6c67e66] - 5 charted song(s)
            CareerSong[] tierSet3 = new[]
            {
                new CareerSong(Guid.Parse("815e8f4d-6568-437a-86e4-cef5e3ab3f95")), // Nine Inch Nails - Discipline
                new CareerSong(Guid.Parse("ef6121fa-9aee-4b96-a644-16fba205d4c8")), // Tilly Louise - Join the Club
                new CareerSong(Guid.Parse("94f4125f-c30a-4807-a69f-4f6b507026c8")), // WhyLucas - Oh, Krissy Baby!
                new CareerSong(Guid.Parse("dc2982c7-a72c-4fdf-8056-8813203f6264")), // Scro - Is This What You Wanted
                new CareerSong(Guid.Parse("3e7849c4-bac4-4749-bfca-e5ccb349bef9")), // Thousand Thoughts - Circles
            };

            // Set 4 [8ea3f49b-5db2-4d0c-9083-98d60b8d6315] - 5 charted song(s)
            CareerSong[] tierSet4 = new[]
            {
                new CareerSong(Guid.Parse("ece8093f-07f3-49ea-9111-efe6776c67c2")), // Vessel - Overdrive
                new CareerSong(Guid.Parse("ebc88cb0-88ec-4797-8181-42f31231beb4")), // Jim's Big Ego - Stress
                new CareerSong(Guid.Parse("56390e0b-debb-4743-a1ba-0e8a401af492")), // Last Dinosaurs - Eleven
                new CareerSong(Guid.Parse("5e961740-ab28-4432-99a3-4323a00af058")), // The Vanished People - Queen of the Night
                new CareerSong(Guid.Parse("b529d933-90cb-4f3b-86ea-50134948344e")), // State Champs - Secrets
            };

            // Set 5 [6d62c365-2239-42ef-baca-645a483886e6] - 5 charted song(s)
            CareerSong[] tierSet5 = new[]
            {
                new CareerSong(Guid.Parse("06a92c7e-b1db-4159-9471-7c3bc6505155")), // The Covasettes - Duvet Thief
                new CareerSong(Guid.Parse("d21e5db8-e372-42bf-bbcb-9fb8a0c74462")), // Davvn - Third Degree
                new CareerSong(Guid.Parse("5c3161e9-099b-446e-985b-d93d90279ab4")), // Frostbitt - 106
                new CareerSong(Guid.Parse("96f805fb-379e-4388-a3d8-d277ac0126a6")), // Hadson - Human God
                new CareerSong(Guid.Parse("e1cdf591-ab4f-4f7f-944f-4874e50d774d")), // Adamic - All of a Sudden
            };

            // Set 6 [9470fcc3-9e88-498e-a95d-4908548d302b] - 5 charted song(s)
            CareerSong[] tierSet6 = new[]
            {
                new CareerSong(Guid.Parse("9b35574b-5557-493c-b9e9-bfbf9f264b07")), // The Polarity - Love Me Pls
                new CareerSong(Guid.Parse("35094d70-ad1f-47e7-9b97-9e8a23ac697c")), // Boom Kitty - Boom Slayer (feat. Scott Foster Harris)
                new CareerSong(Guid.Parse("783e6fa5-2d5f-4a8c-8004-3172830d7f8e")), // Another One Down! - Exeter
                new CareerSong(Guid.Parse("5a69ed2c-da43-45e8-9551-c6f218a5ac05")), // Kingseeker - Butterflies
                new CareerSong(Guid.Parse("a370639a-64b9-4f4f-a054-07754a8632a2")), // Atomic Guava - Cowboy Tanaka
            };

            // Set 7 [0de00512-f126-4c44-806d-51a21be05f31] - 5 charted song(s)
            CareerSong[] tierSet7 = new[]
            {
                new CareerSong(Guid.Parse("065a1e09-7735-4cb2-a633-01b764c3743a")), // Prismia - Don't Look!
                new CareerSong(Guid.Parse("a4f4eefc-b14f-4569-b52f-98496fe5a8ef")), // Cantervice - The Masquerade
                new CareerSong(Guid.Parse("9647a6b9-7cd4-48f2-b5f7-42da96d156c6")), // Blight Town - Al Gore Rhythm
                new CareerSong(Guid.Parse("baa78ac2-9f45-408a-8b9b-e19bd1219e3e")), // Palette Knife - Avatar the Last Cakebender
                new CareerSong(Guid.Parse("05a9f3fc-64d6-41f4-9289-e75299254e74")), // Gnarlemagne - Ain't Askin for Much
            };

            // Set 8 [b5af0d9c-cf75-4f4c-8bda-3387db5c093a] - 5 charted song(s)
            CareerSong[] tierSet8 = new[]
            {
                new CareerSong(Guid.Parse("302702bf-d0e4-4eb2-b73e-dc319086f4e4")), // Our Common Collapse - Languish
                new CareerSong(Guid.Parse("0155ec33-35c8-4a4f-b415-e4b26870e474")), // Bitbreaker - God Only Knows (feat. Kasane Teto)
                new CareerSong(Guid.Parse("99d7b85c-306c-4376-a363-7ec682ed5aa3")), // Surefire - Salt the Wound
                new CareerSong(Guid.Parse("5c13bf2c-7830-43df-a64e-d8529d418722")), // Four Year Strong - We All Float Down Here
                new CareerSong(Guid.Parse("ffcd4b9a-c0a2-4546-94a6-5bf60c035a19")), // Vera Kay - Alibi
            };

            // Career Finale [a89dc994-024a-4075-92dc-05106fa333d7] - 1 charted song(s)
            CareerSong[] tierCareerFinale = new[]
            {
                new CareerSong(Guid.Parse("0b1e8054-65f6-4db3-81b4-ed30b8030609")), // Prototype - Synthespian
            };

            CareerTier[] tiers =
            {
                new()
                {
                    Id = new Guid("40415935-072e-43c9-8e83-2e1f31f678c7"),
                    Name = "Set 1",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 0,
                    Songs = tierSet1,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("1eaa070a-3c99-4af8-8023-bc0c0a40c855"),
                    Name = "Set 2",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 18,
                    Songs = tierSet2,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("6fa180b7-1425-435c-bcbc-7115a6c67e66"),
                    Name = "Set 3",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 36,
                    Songs = tierSet3,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("8ea3f49b-5db2-4d0c-9083-98d60b8d6315"),
                    Name = "Set 4",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 54,
                    Songs = tierSet4,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("6d62c365-2239-42ef-baca-645a483886e6"),
                    Name = "Set 5",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 72,
                    Songs = tierSet5,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("9470fcc3-9e88-498e-a95d-4908548d302b"),
                    Name = "Set 6",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 90,
                    Songs = tierSet6,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("0de00512-f126-4c44-806d-51a21be05f31"),
                    Name = "Set 7",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 108,
                    Songs = tierSet7,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("b5af0d9c-cf75-4f4c-8bda-3387db5c093a"),
                    Name = "Set 8",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 126,
                    Songs = tierSet8,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("a89dc994-024a-4075-92dc-05106fa333d7"),
                    Name = "Career Finale",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 144,
                    Songs = tierCareerFinale,
                    VenueSize = VenueSize.Epic,
                },
            };

            return new CareerPreset(
                new Guid("e815a16a-abcf-4d4f-8188-2680cb06b36f"),
                "YARG Setlist 1 - Drums Career",
                "Go in hard and become the best drummer in all the land!",
                null,
                "yarg",
                true,
                tiers);
        }

        private static CareerPreset YargSetlistGuitarCareer()
        {
            // Set 1 [efd6d53d-1ca3-4eeb-8148-0ea19a65c329] - 5 charted song(s)
            CareerSong[] tierSet1 = new[]
            {
                new CareerSong(Guid.Parse("a1a97c1d-19ea-48b4-aa2d-8e0bb69c9992")), // Jets Overhead - No Nations
                new CareerSong(Guid.Parse("c0fddcf4-deeb-4b98-8d00-0b98f0ff3882")), // TrackTribe - Guess I'll Never Know
                new CareerSong(Guid.Parse("a1474ea6-ce86-4a86-85c4-8fb596dd8285")), // Jonathan Coulton - Square Things
                new CareerSong(Guid.Parse("530a0afc-da9c-4951-abdd-9d63df35165a")), // NyxTheShield - Numb The Mind
                new CareerSong(Guid.Parse("06a92c7e-b1db-4159-9471-7c3bc6505155")), // The Covasettes - Duvet Thief
            };

            // Set 2 [9470bab4-6b35-4cb4-ba3b-0c0e6e3b9a72] - 5 charted song(s)
            CareerSong[] tierSet2 = new[]
            {
                new CareerSong(Guid.Parse("56390e0b-debb-4743-a1ba-0e8a401af492")), // Last Dinosaurs - Eleven
                new CareerSong(Guid.Parse("bbc23ee6-4336-4fb5-990e-e03a9841bb8c")), // Marta Vega - Oxygen
                new CareerSong(Guid.Parse("d21e5db8-e372-42bf-bbcb-9fb8a0c74462")), // Davvn - Third Degree
                new CareerSong(Guid.Parse("dca3cc66-f65d-4709-bcda-eb5250c2e4b7")), // Used to Be Valentines - Beverly
                new CareerSong(Guid.Parse("7eb17eb8-6379-48f4-a60d-ae61b17571b9")), // The Gang - We Are the Gang
            };

            // Set 3 [689c6934-52fe-4034-a597-2385201c97be] - 5 charted song(s)
            CareerSong[] tierSet3 = new[]
            {
                new CareerSong(Guid.Parse("ffcd4b9a-c0a2-4546-94a6-5bf60c035a19")), // Vera Kay - Alibi
                new CareerSong(Guid.Parse("7544dbdb-4eda-4a77-8e59-bb6c235504cb")), // Carter Vail - I Don't Wanna Talk
                new CareerSong(Guid.Parse("ef6121fa-9aee-4b96-a644-16fba205d4c8")), // Tilly Louise - Join the Club
                new CareerSong(Guid.Parse("ece8093f-07f3-49ea-9111-efe6776c67c2")), // Vessel - Overdrive
                new CareerSong(Guid.Parse("8d3137f4-373a-413d-940c-dc0b2338c1ac")), // NateWantsToBattle - To Let Go
            };

            // Set 4 [f5da4315-e88d-4be0-97ca-325869be495d] - 5 charted song(s)
            CareerSong[] tierSet4 = new[]
            {
                new CareerSong(Guid.Parse("e1cdf591-ab4f-4f7f-944f-4874e50d774d")), // Adamic - All of a Sudden
                new CareerSong(Guid.Parse("783e6fa5-2d5f-4a8c-8004-3172830d7f8e")), // Another One Down! - Exeter
                new CareerSong(Guid.Parse("3e7849c4-bac4-4749-bfca-e5ccb349bef9")), // Thousand Thoughts - Circles
                new CareerSong(Guid.Parse("b529d933-90cb-4f3b-86ea-50134948344e")), // State Champs - Secrets
                new CareerSong(Guid.Parse("9e3f47e3-7d12-4399-8a48-3e47155b6c15")), // Bob Kulick and David Glen Eisley - Sweet Victory
            };

            // Set 5 [a4b60dc3-fe5d-4368-8e95-19a8aff18b89] - 5 charted song(s)
            CareerSong[] tierSet5 = new[]
            {
                new CareerSong(Guid.Parse("c2ab2b15-edc9-40fe-9828-bd9503f4c09d")), // The Sterns - About the Author
                new CareerSong(Guid.Parse("abe11359-0565-4b39-85de-221d06c0cba4")), // Good Kid - Nomu
                new CareerSong(Guid.Parse("99d7b85c-306c-4376-a363-7ec682ed5aa3")), // Surefire - Salt the Wound
                new CareerSong(Guid.Parse("42d0e0f8-7767-4148-8cfc-1b5eb2c529d6")), // Saturdays at Your Place - Eat Me Alive
                new CareerSong(Guid.Parse("dc2982c7-a72c-4fdf-8056-8813203f6264")), // Scro - Is This What You Wanted
            };

            // Set 6 [0fca3275-4011-47f5-974e-05c151c3434a] - 5 charted song(s)
            CareerSong[] tierSet6 = new[]
            {
                new CareerSong(Guid.Parse("1fb2ce9a-4f52-40e6-8a23-df02b6136308")), // Frantic Memories - Song of November
                new CareerSong(Guid.Parse("af0b1b71-10ca-493e-99c3-6256633340f3")), // RinRin - The Game
                new CareerSong(Guid.Parse("302702bf-d0e4-4eb2-b73e-dc319086f4e4")), // Our Common Collapse - Languish
                new CareerSong(Guid.Parse("1f36bed1-8e79-40fc-aabb-bce036b03903")), // Auris - They Call
                new CareerSong(Guid.Parse("05a9f3fc-64d6-41f4-9289-e75299254e74")), // Gnarlemagne - Ain't Askin for Much
            };

            // Set 7 [7f01af00-0c74-4c16-a3f7-c9169c795bad] - 5 charted song(s)
            CareerSong[] tierSet7 = new[]
            {
                new CareerSong(Guid.Parse("bfced079-86df-4720-b7ae-c98f3508120b")), // Telethon - Positively Clark Street
                new CareerSong(Guid.Parse("96f805fb-379e-4388-a3d8-d277ac0126a6")), // Hadson - Human God
                new CareerSong(Guid.Parse("c0d6bd2c-b49a-4464-bb43-3de18fef6366")), // Luminism - Poser
                new CareerSong(Guid.Parse("baa78ac2-9f45-408a-8b9b-e19bd1219e3e")), // Palette Knife - Avatar the Last Cakebender
                new CareerSong(Guid.Parse("a370639a-64b9-4f4f-a054-07754a8632a2")), // Atomic Guava - Cowboy Tanaka
            };

            // Set 8 [0cdac90f-bf02-409a-9eec-c05885b26b77] - 5 charted song(s)
            CareerSong[] tierSet8 = new[]
            {
                new CareerSong(Guid.Parse("11ffcf43-64a5-4caf-9986-d53b78d73e3e")), // bottom bunk - pizza rolls
                new CareerSong(Guid.Parse("9647a6b9-7cd4-48f2-b5f7-42da96d156c6")), // Blight Town - Al Gore Rhythm
                new CareerSong(Guid.Parse("f6a4fa3b-518b-41b7-a46a-7e7dda58b7cc")), // Groundlift - Bottleneck
                new CareerSong(Guid.Parse("ebc88cb0-88ec-4797-8181-42f31231beb4")), // Jim's Big Ego - Stress
                new CareerSong(Guid.Parse("0b1e8054-65f6-4db3-81b4-ed30b8030609")), // Prototype - Synthespian
            };

            // Career Finale [a7df7dd1-13ad-4f03-98e4-40deb213d70b] - 1 charted song(s)
            CareerSong[] tierCareerFinale = new[]
            {
                new CareerSong(Guid.Parse("43ea77fb-adcf-470e-873d-0b88ce386a0e")), // Krilloan - Emperor Rising
            };

            CareerTier[] tiers =
            {
                new()
                {
                    Id = new Guid("efd6d53d-1ca3-4eeb-8148-0ea19a65c329"),
                    Name = "Set 1",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 0,
                    Songs = tierSet1,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("9470bab4-6b35-4cb4-ba3b-0c0e6e3b9a72"),
                    Name = "Set 2",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 18,
                    Songs = tierSet2,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("689c6934-52fe-4034-a597-2385201c97be"),
                    Name = "Set 3",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 36,
                    Songs = tierSet3,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("f5da4315-e88d-4be0-97ca-325869be495d"),
                    Name = "Set 4",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 54,
                    Songs = tierSet4,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("a4b60dc3-fe5d-4368-8e95-19a8aff18b89"),
                    Name = "Set 5",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 72,
                    Songs = tierSet5,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("0fca3275-4011-47f5-974e-05c151c3434a"),
                    Name = "Set 6",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 90,
                    Songs = tierSet6,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("7f01af00-0c74-4c16-a3f7-c9169c795bad"),
                    Name = "Set 7",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 108,
                    Songs = tierSet7,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("0cdac90f-bf02-409a-9eec-c05885b26b77"),
                    Name = "Set 8",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 126,
                    Songs = tierSet8,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("a7df7dd1-13ad-4f03-98e4-40deb213d70b"),
                    Name = "Career Finale",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 144,
                    Songs = tierCareerFinale,
                    VenueSize = VenueSize.Epic,
                },
            };

            return new CareerPreset(
                new Guid("2672de70-8e7d-44cf-b274-63b197be429b"),
                "YARG Setlist 1 - Guitar Career",
                "Live out your dream of being the guitarist at the front of the stage! Featuring songs from YARG Setlist 1.",
                null,
                "yarg",
                true,
                tiers);
        }

        private static CareerPreset YargSetlistKeysCareer()
        {
            // Set 1 [59b26c43-21de-4e76-8553-78bdfb48ae54] - 5 charted song(s)
            CareerSong[] tierSet1 = new[]
            {
                new CareerSong(Guid.Parse("a1a97c1d-19ea-48b4-aa2d-8e0bb69c9992")), // Jets Overhead - No Nations
                new CareerSong(Guid.Parse("c0fddcf4-deeb-4b98-8d00-0b98f0ff3882")), // TrackTribe - Guess I'll Never Know
                new CareerSong(Guid.Parse("ffcd4b9a-c0a2-4546-94a6-5bf60c035a19")), // Vera Kay - Alibi
                new CareerSong(Guid.Parse("45faef17-1e4b-4349-a907-d7b0ae0f6b95")), // Red Vox - In the Garden
                new CareerSong(Guid.Parse("05a9f3fc-64d6-41f4-9289-e75299254e74")), // Gnarlemagne - Ain't Askin for Much
            };

            // Set 2 [43cbd177-7186-4a98-b03a-7ef2bac6ba2d] - 5 charted song(s)
            CareerSong[] tierSet2 = new[]
            {
                new CareerSong(Guid.Parse("c2ab2b15-edc9-40fe-9828-bd9503f4c09d")), // The Sterns - About the Author
                new CareerSong(Guid.Parse("8d3137f4-373a-413d-940c-dc0b2338c1ac")), // NateWantsToBattle - To Let Go
                new CareerSong(Guid.Parse("a1474ea6-ce86-4a86-85c4-8fb596dd8285")), // Jonathan Coulton - Square Things
                new CareerSong(Guid.Parse("f492da61-1cb4-4635-a0c7-099d3d0ea4f2")), // Alohaii - Seasons (feat. Shiki Miyoshino)
                new CareerSong(Guid.Parse("f2f32625-8362-4824-a457-31e365d032c6")), // Pinegrove - Need 2
            };

            // Set 3 [fa950cac-60a7-46b8-a9b4-7ebfe58dd3c1] - 5 charted song(s)
            CareerSong[] tierSet3 = new[]
            {
                new CareerSong(Guid.Parse("7eb17eb8-6379-48f4-a60d-ae61b17571b9")), // The Gang - We Are the Gang
                new CareerSong(Guid.Parse("00cf27a1-37f9-4234-80c7-d3bca9068227")), // Nana Asteria - Show Ya
                new CareerSong(Guid.Parse("7544dbdb-4eda-4a77-8e59-bb6c235504cb")), // Carter Vail - I Don't Wanna Talk
                new CareerSong(Guid.Parse("b5e52cdb-914d-4a56-8e08-675920d549cd")), // Heartsick - Sadness (feat. Sapphire Noel)
                new CareerSong(Guid.Parse("815e8f4d-6568-437a-86e4-cef5e3ab3f95")), // Nine Inch Nails - Discipline
            };

            // Set 4 [c845023e-6020-41db-bda6-e432c950d593] - 5 charted song(s)
            CareerSong[] tierSet4 = new[]
            {
                new CareerSong(Guid.Parse("4f2ccdfb-4916-4333-a3cc-a948e639c7fb")), // JubyPhonic - Oopsie Daisy
                new CareerSong(Guid.Parse("06a92c7e-b1db-4159-9471-7c3bc6505155")), // The Covasettes - Duvet Thief
                new CareerSong(Guid.Parse("35094d70-ad1f-47e7-9b97-9e8a23ac697c")), // Boom Kitty - Boom Slayer (feat. Scott Foster Harris)
                new CareerSong(Guid.Parse("eb0354b7-7687-4ea1-a9ab-f04fcaa3530f")), // Lemon Demon - Fine
                new CareerSong(Guid.Parse("359d9f75-6219-4fdf-a465-fc52767e444f")), // Portraits of Tracy - The Afterparty
            };

            // Set 5 [b38d237d-90f6-4a29-98ae-2eddfe265126] - 5 charted song(s)
            CareerSong[] tierSet5 = new[]
            {
                new CareerSong(Guid.Parse("bfced079-86df-4720-b7ae-c98f3508120b")), // Telethon - Positively Clark Street
                new CareerSong(Guid.Parse("2672fd8a-574e-4bd2-8429-87fe57967226")), // FIG - Splinter
                new CareerSong(Guid.Parse("c1b450e0-a3cc-44b0-b048-ba4550c657bf")), // Roomie - It Kills Me
                new CareerSong(Guid.Parse("54a0e0e2-1fca-4e17-985d-0d442e93e2c1")), // Flying Raccoon Suit - Long in the Tooth
                new CareerSong(Guid.Parse("9e3f47e3-7d12-4399-8a48-3e47155b6c15")), // Bob Kulick and David Glen Eisley - Sweet Victory
            };

            // Set 6 [f2f29ddd-11a1-44d8-a9bb-70d08f4153b5] - 5 charted song(s)
            CareerSong[] tierSet6 = new[]
            {
                new CareerSong(Guid.Parse("5e961740-ab28-4432-99a3-4323a00af058")), // The Vanished People - Queen of the Night
                new CareerSong(Guid.Parse("7fadd9a9-347b-4134-b635-86ceac65af35")), // CircusP - Better Off Worse (feat. Flower)
                new CareerSong(Guid.Parse("ef6121fa-9aee-4b96-a644-16fba205d4c8")), // Tilly Louise - Join the Club
                new CareerSong(Guid.Parse("9b35574b-5557-493c-b9e9-bfbf9f264b07")), // The Polarity - Love Me Pls
                new CareerSong(Guid.Parse("94f4125f-c30a-4807-a69f-4f6b507026c8")), // WhyLucas - Oh, Krissy Baby!
            };

            // Set 7 [04f655c9-bb5c-4562-ad6f-b9b5c23ff61f] - 5 charted song(s)
            CareerSong[] tierSet7 = new[]
            {
                new CareerSong(Guid.Parse("0155ec33-35c8-4a4f-b415-e4b26870e474")), // Bitbreaker - God Only Knows (feat. Kasane Teto)
                new CareerSong(Guid.Parse("6c379b52-b62a-4882-b07d-ed80ec630d51")), // See You at Rogers - Choked Up
                new CareerSong(Guid.Parse("6119a336-1d5b-40ea-a5ff-fbddcc14c4f3")), // LilDeuceDeuce - Everybody Do the Flop
                new CareerSong(Guid.Parse("baa78ac2-9f45-408a-8b9b-e19bd1219e3e")), // Palette Knife - Avatar the Last Cakebender
                new CareerSong(Guid.Parse("7ad055cd-84df-496a-9c01-49a1f494b879")), // InVerSe - Blue (feat. Miori Celesta)
            };

            // Set 8 [d98c05ea-69c3-4176-bffe-4503d85c0ca4] - 5 charted song(s)
            CareerSong[] tierSet8 = new[]
            {
                new CareerSong(Guid.Parse("cca18aa1-8f23-45a3-b605-e2b6334740a7")), // Garlagan - Do
                new CareerSong(Guid.Parse("44fc0692-9d15-4cab-9156-05432ad7dc7d")), // Electric Swing Circus - Empires
                new CareerSong(Guid.Parse("07eee719-82c0-4874-aa3e-f55a5cb73723")), // Fries on the Side - I'm a Bug
                new CareerSong(Guid.Parse("fc183679-f59f-4861-893f-0c6f0b70cede")), // White Coven - Rambling Rose
                new CareerSong(Guid.Parse("8287d828-ee4e-4bc7-bfad-ea4afbfc5b12")), // Glass Beach - Bedroom Community
            };

            // Career Finale [dd651148-e47a-4522-9dba-4c809e1030da] - 1 charted song(s)
            CareerSong[] tierCareerFinale = new[]
            {
                new CareerSong(Guid.Parse("377a0226-9491-40a4-a842-753125de332b")), // RO1 - A Visitant (feat. Victor Borba)
            };

            CareerTier[] tiers =
            {
                new()
                {
                    Id = new Guid("59b26c43-21de-4e76-8553-78bdfb48ae54"),
                    Name = "Set 1",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 0,
                    Songs = tierSet1,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("43cbd177-7186-4a98-b03a-7ef2bac6ba2d"),
                    Name = "Set 2",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 18,
                    Songs = tierSet2,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("fa950cac-60a7-46b8-a9b4-7ebfe58dd3c1"),
                    Name = "Set 3",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 36,
                    Songs = tierSet3,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("c845023e-6020-41db-bda6-e432c950d593"),
                    Name = "Set 4",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 54,
                    Songs = tierSet4,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("b38d237d-90f6-4a29-98ae-2eddfe265126"),
                    Name = "Set 5",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 72,
                    Songs = tierSet5,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("f2f29ddd-11a1-44d8-a9bb-70d08f4153b5"),
                    Name = "Set 6",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 90,
                    Songs = tierSet6,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("04f655c9-bb5c-4562-ad6f-b9b5c23ff61f"),
                    Name = "Set 7",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 108,
                    Songs = tierSet7,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("d98c05ea-69c3-4176-bffe-4503d85c0ca4"),
                    Name = "Set 8",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 126,
                    Songs = tierSet8,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("dd651148-e47a-4522-9dba-4c809e1030da"),
                    Name = "Career Finale",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 144,
                    Songs = tierCareerFinale,
                    VenueSize = VenueSize.Epic,
                },
            };

            return new CareerPreset(
                new Guid("045e19ad-c2cc-4200-9c0d-4ed4e8c579f1"),
                "YARG Setlist 1 - Keys Career",
                "Master the piano and provide colorful performances as a keyboardist!",
                null,
                "yarg",
                true,
                tiers);
        }

        private static CareerPreset YargSetlistVocalsCareer()
        {
            // Set 1 [370cbe00-094d-4365-a97c-d2f990934ce9] - 5 charted song(s)
            CareerSong[] tierSet1 = new[]
            {
                new CareerSong(Guid.Parse("a1a97c1d-19ea-48b4-aa2d-8e0bb69c9992")), // Jets Overhead - No Nations
                new CareerSong(Guid.Parse("5a69ed2c-da43-45e8-9551-c6f218a5ac05")), // Kingseeker - Butterflies
                new CareerSong(Guid.Parse("5683c3f8-d251-490c-a46d-f0efb73743ef")), // Stone Deep - Runnin' Man
                new CareerSong(Guid.Parse("065a1e09-7735-4cb2-a633-01b764c3743a")), // Prismia - Don't Look!
                new CareerSong(Guid.Parse("a1474ea6-ce86-4a86-85c4-8fb596dd8285")), // Jonathan Coulton - Square Things
            };

            // Set 2 [8d4d67a2-7716-404d-9802-d0f28159ca54] - 5 charted song(s)
            CareerSong[] tierSet2 = new[]
            {
                new CareerSong(Guid.Parse("e1cdf591-ab4f-4f7f-944f-4874e50d774d")), // Adamic - All of a Sudden
                new CareerSong(Guid.Parse("d21e5db8-e372-42bf-bbcb-9fb8a0c74462")), // Davvn - Third Degree
                new CareerSong(Guid.Parse("56390e0b-debb-4743-a1ba-0e8a401af492")), // Last Dinosaurs - Eleven
                new CareerSong(Guid.Parse("54a0e0e2-1fca-4e17-985d-0d442e93e2c1")), // Flying Raccoon Suit - Long in the Tooth
                new CareerSong(Guid.Parse("bbc23ee6-4336-4fb5-990e-e03a9841bb8c")), // Marta Vega - Oxygen
            };

            // Set 3 [45c83019-88e2-4cc0-b68c-2a35f81bb52a] - 5 charted song(s)
            CareerSong[] tierSet3 = new[]
            {
                new CareerSong(Guid.Parse("dca3cc66-f65d-4709-bcda-eb5250c2e4b7")), // Used to Be Valentines - Beverly
                new CareerSong(Guid.Parse("45faef17-1e4b-4349-a907-d7b0ae0f6b95")), // Red Vox - In the Garden
                new CareerSong(Guid.Parse("f492da61-1cb4-4635-a0c7-099d3d0ea4f2")), // Alohaii - Seasons (feat. Shiki Miyoshino)
                new CareerSong(Guid.Parse("783e6fa5-2d5f-4a8c-8004-3172830d7f8e")), // Another One Down! - Exeter
                new CareerSong(Guid.Parse("359d9f75-6219-4fdf-a465-fc52767e444f")), // Portraits of Tracy - The Afterparty
            };

            // Set 4 [6c11ffc6-db04-4d84-b36f-cd435aa89d91] - 5 charted song(s)
            CareerSong[] tierSet4 = new[]
            {
                new CareerSong(Guid.Parse("4f2ccdfb-4916-4333-a3cc-a948e639c7fb")), // JubyPhonic - Oopsie Daisy
                new CareerSong(Guid.Parse("2672fd8a-574e-4bd2-8429-87fe57967226")), // FIG - Splinter
                new CareerSong(Guid.Parse("815e8f4d-6568-437a-86e4-cef5e3ab3f95")), // Nine Inch Nails - Discipline
                new CareerSong(Guid.Parse("ef6121fa-9aee-4b96-a644-16fba205d4c8")), // Tilly Louise - Join the Club
                new CareerSong(Guid.Parse("9e3f47e3-7d12-4399-8a48-3e47155b6c15")), // Bob Kulick and David Glen Eisley - Sweet Victory
            };

            // Set 5 [9373c4a0-e73c-4d4c-bff2-4f53a2ca155c] - 5 charted song(s)
            CareerSong[] tierSet5 = new[]
            {
                new CareerSong(Guid.Parse("06a92c7e-b1db-4159-9471-7c3bc6505155")), // The Covasettes - Duvet Thief
                new CareerSong(Guid.Parse("00cf27a1-37f9-4234-80c7-d3bca9068227")), // Nana Asteria - Show Ya
                new CareerSong(Guid.Parse("7544dbdb-4eda-4a77-8e59-bb6c235504cb")), // Carter Vail - I Don't Wanna Talk
                new CareerSong(Guid.Parse("af0b1b71-10ca-493e-99c3-6256633340f3")), // RinRin - The Game
                new CareerSong(Guid.Parse("8287d828-ee4e-4bc7-bfad-ea4afbfc5b12")), // Glass Beach - Bedroom Community
            };

            // Set 6 [24a804c5-ba05-4390-baba-2cfda9f8eb83] - 5 charted song(s)
            CareerSong[] tierSet6 = new[]
            {
                new CareerSong(Guid.Parse("5e961740-ab28-4432-99a3-4323a00af058")), // The Vanished People - Queen of the Night
                new CareerSong(Guid.Parse("ebc88cb0-88ec-4797-8181-42f31231beb4")), // Jim's Big Ego - Stress
                new CareerSong(Guid.Parse("ffcd4b9a-c0a2-4546-94a6-5bf60c035a19")), // Vera Kay - Alibi
                new CareerSong(Guid.Parse("8d3137f4-373a-413d-940c-dc0b2338c1ac")), // NateWantsToBattle - To Let Go
                new CareerSong(Guid.Parse("377a0226-9491-40a4-a842-753125de332b")), // RO1 - A Visitant (feat. Victor Borba)
            };

            // Set 7 [8ec4fd12-7f88-4e93-b7a8-c109f4d5cb31] - 5 charted song(s)
            CareerSong[] tierSet7 = new[]
            {
                new CareerSong(Guid.Parse("6c379b52-b62a-4882-b07d-ed80ec630d51")), // See You at Rogers - Choked Up
                new CareerSong(Guid.Parse("a370639a-64b9-4f4f-a054-07754a8632a2")), // Atomic Guava - Cowboy Tanaka
                new CareerSong(Guid.Parse("44fc0692-9d15-4cab-9156-05432ad7dc7d")), // Electric Swing Circus - Empires
                new CareerSong(Guid.Parse("94f4125f-c30a-4807-a69f-4f6b507026c8")), // WhyLucas - Oh, Krissy Baby!
                new CareerSong(Guid.Parse("dc2982c7-a72c-4fdf-8056-8813203f6264")), // Scro - Is This What You Wanted
            };

            // Set 8 [fda603d4-bf5a-4775-a399-541a323a75d5] - 5 charted song(s)
            CareerSong[] tierSet8 = new[]
            {
                new CareerSong(Guid.Parse("c0d6bd2c-b49a-4464-bb43-3de18fef6366")), // Luminism - Poser
                new CareerSong(Guid.Parse("baa78ac2-9f45-408a-8b9b-e19bd1219e3e")), // Palette Knife - Avatar the Last Cakebender
                new CareerSong(Guid.Parse("78496b73-17c6-434c-a8ef-7a0687fd6d91")), // Jamie Paige - I Wish That I Could Fall (feat. GUMI)
                new CareerSong(Guid.Parse("abe11359-0565-4b39-85de-221d06c0cba4")), // Good Kid - Nomu
                new CareerSong(Guid.Parse("395b26a6-9f7a-4f81-9005-1b16d3ce65f9")), // Space Weather - Dancing Demons
            };

            // Career Finale [ea99cb06-7b42-42e9-bb6f-8f2e656760ec] - 2 charted song(s)
            CareerSong[] tierCareerFinale = new[]
            {
                new CareerSong(Guid.Parse("7ad055cd-84df-496a-9c01-49a1f494b879")), // InVerSe - Blue (feat. Miori Celesta)
                new CareerSong(Guid.Parse("cca18aa1-8f23-45a3-b605-e2b6334740a7")), // Garlagan - Do
            };

            CareerTier[] tiers =
            {
                new()
                {
                    Id = new Guid("370cbe00-094d-4365-a97c-d2f990934ce9"),
                    Name = "Set 1",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 0,
                    Songs = tierSet1,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("8d4d67a2-7716-404d-9802-d0f28159ca54"),
                    Name = "Set 2",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 18,
                    Songs = tierSet2,
                    VenueSize = VenueSize.Small,
                },
                new()
                {
                    Id = new Guid("45c83019-88e2-4cc0-b68c-2a35f81bb52a"),
                    Name = "Set 3",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 36,
                    Songs = tierSet3,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("6c11ffc6-db04-4d84-b36f-cd435aa89d91"),
                    Name = "Set 4",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 54,
                    Songs = tierSet4,
                    VenueSize = VenueSize.Medium,
                },
                new()
                {
                    Id = new Guid("9373c4a0-e73c-4d4c-bff2-4f53a2ca155c"),
                    Name = "Set 5",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 72,
                    Songs = tierSet5,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("24a804c5-ba05-4390-baba-2cfda9f8eb83"),
                    Name = "Set 6",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 90,
                    Songs = tierSet6,
                    VenueSize = VenueSize.Large,
                },
                new()
                {
                    Id = new Guid("8ec4fd12-7f88-4e93-b7a8-c109f4d5cb31"),
                    Name = "Set 7",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 108,
                    Songs = tierSet7,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("fda603d4-bf5a-4775-a399-541a323a75d5"),
                    Name = "Set 8",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 126,
                    Songs = tierSet8,
                    VenueSize = VenueSize.Epic,
                },
                new()
                {
                    Id = new Guid("ea99cb06-7b42-42e9-bb6f-8f2e656760ec"),
                    Name = "Career Finale",
                    UnlockType = UnlockType.StarCount,
                    UnlockCriteria = 144,
                    Songs = tierCareerFinale,
                    VenueSize = VenueSize.Epic,
                },
            };

            return new CareerPreset(
                new Guid("d26276db-3fb4-4db2-a3e2-ed6d2a3feec7"),
                "YARG Setlist 1 - Vocals Career",
                "Sing everything! Make your presence known as everyone's favorite lead vocalist.",
                null,
                "yarg",
                true,
                tiers);
        }
    }
}
