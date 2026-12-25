#region license
// Razor: An Ultima Online Assistant
// Copyright (c) 2022 Razor Development Community on GitHub <https://github.com/markdwags/Razor>
// 
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.
#endregion

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml;
using Assistant.UI;

namespace Assistant.Filters
{
    public static class SoundMusicManager
    {
        private static CheckedListBox _soundFilterList;
        private static ComboBox _playableMusicList;
        private static CheckedListBox _musicFilterList;

        private static List<Sound> SoundFilters = new List<Sound>();
        private static List<Sound> SoundList = new List<Sound>();

        private static List<Music> MusicList = new List<Music>();
        private static HashSet<int> MusicFilters = new HashSet<int>();

        public static void SetControls(CheckedListBox soundFilterList, ComboBox playableMusicList,
            CheckedListBox musicFilterList)
        {
            _musicFilterList = musicFilterList;
            _soundFilterList = soundFilterList;
            _playableMusicList = playableMusicList;
        }

        public class Sound
        {
            public string Name { get; set; }
            public Serial Serial { get; set; }

            public override string ToString()
            {
                return $"{Name} ({Serial})";
            }
        }

        public class Music
        {
            public string Name { get; set; }
            public int Id { get; set; }
            public bool Loop { get; set; }
            public TimeSpan? Length { get; set; }

            public override string ToString()
            {
                return $"{Name} ({Id})";
            }
        }

        public static bool IsFilteredSound(Serial serial, out string name)
        {
            foreach (Sound filter in SoundFilters)
            {
                if (filter.Serial == serial)
                {
                    name = filter.Name;
                    return true;
                }
            }

            name = string.Empty;
            return false;
        }

        public static bool IsFilteredSound(ushort serial, out string name)
        {
            foreach (Sound filter in SoundFilters)
            {
                if (filter.Serial == serial)
                {
                    name = filter.Name;
                    return true;
                }
            }

            name = string.Empty;
            return false;
        }

        public static bool IsFilteredMusic(int musicId)
        {
            return MusicFilters.Contains(musicId) && Config.GetBool("MusicFilterEnabled");
        }

        public static void SetMusicFilter(Music music, bool filter)
        {
            if (filter ? MusicFilters.Add(music.Id) : MusicFilters.Remove(music.Id))
                AreaMusic.OnFilterChanged();
        }

        public static string GetSoundName(ushort soundId)
        {
            if (SoundList.Count == 0)
                RedrawList();

            foreach (Sound sound in SoundList)
            {
                if (sound.Serial == soundId)
                {
                    return sound.Name;
                }
            }

            return "(unknown)";
        }
        
        public static int GetSoundId(string name)
        {
            if (SoundList.Count == 0)
                RedrawList();

            foreach (Sound sound in SoundList)
            {
                if (sound.Name.Equals(name))
                {
                    return sound.Serial;
                }
            }

            return Serial.MinusOne;
        }

        public static List<Sound> GetAllSounds()
        {
            if (SoundList.Count == 0)
                RedrawList();

            return SoundList;
        }

        public static string GetMusicName(int musicId, out bool loop)
        {
            if (MusicList.Count == 0)
                RedrawList();

            foreach (Music music in MusicList)
            {
                if (music.Id == musicId)
                {
                    loop = music.Loop;
                    return music.Name;
                }
            }

            loop = false;
            return "(unknown)";
        }

        /// <summary>
        /// How long a track plays, or zero if that is not known
        /// </summary>
        public static TimeSpan GetMusicLength(int musicId)
        {
            if (MusicList.Count == 0)
                RedrawList();

            Music music = MusicList.Find(x => x.Id == musicId);

            if (music == null)
                return TimeSpan.Zero;

            if (music.Length == null)
            {
                try
                {
                    string path = $"{Client.Instance.GetUoFilePath()}\\Music\\Digital\\{music.Name}";

                    if (!path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                        path += ".mp3";

                    music.Length = File.Exists(path) ? GetMp3Length(File.ReadAllBytes(path)) : TimeSpan.Zero;
                }
                catch
                {
                    music.Length = TimeSpan.Zero;
                }
            }

            return music.Length.Value;
        }

        // kbit/s of MPEG 1 and MPEG 2/2.5 layer III
        private static readonly int[] Mp3BitRates1 = {0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320};
        private static readonly int[] Mp3BitRates2 = {0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160};
        private static readonly int[] Mp3SampleRates = {44100, 48000, 32000};

        private static TimeSpan GetMp3Length(byte[] data)
        {
            double seconds = 0;
            int pos = 0;

            // Skip the ID3 tag, it can contain a picture
            if (data.Length > 10 && data[0] == 'I' && data[1] == 'D' && data[2] == '3')
                pos = 10 + ((data[6] << 21) | (data[7] << 14) | (data[8] << 7) | data[9]);

            // Add up all frames, that also works with a variable bit rate
            while (pos + 4 <= data.Length)
            {
                int version = (data[pos + 1] >> 3) & 3; // 0 = 2.5, 2 = 2, 3 = 1
                int layer = (data[pos + 1] >> 1) & 3; // 1 = III
                int bitRate = data[pos + 2] >> 4;
                int sampleRate = (data[pos + 2] >> 2) & 3;

                if (data[pos] != 0xFF || (data[pos + 1] & 0xE0) != 0xE0 || version == 1 || layer != 1 ||
                    bitRate == 0 || bitRate == 15 || sampleRate == 3)
                {
                    pos++;
                    continue;
                }

                int rate = Mp3SampleRates[sampleRate] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
                int samples = version == 3 ? 1152 : 576;
                int bits = (version == 3 ? Mp3BitRates1 : Mp3BitRates2)[bitRate] * 1000;

                seconds += (double) samples / rate;
                pos += samples / 8 * bits / rate + ((data[pos + 2] >> 1) & 1);
            }

            return TimeSpan.FromSeconds(seconds);
        }

        public static void AddSoundFilter(Sound filter)
        {
            int index = SoundFilters.FindIndex(x => x.Name == filter.Name && x.Serial == filter.Serial);

            if (index < 0)
            {
                SoundFilters.Add(filter);
            }
        }

        public static void RemoveSoundFilter(Sound filter)
        {
            int index = SoundFilters.FindIndex(x => x.Name == filter.Name && x.Serial == filter.Serial);

            if (index >= 0)
            {
                SoundFilters.RemoveAt(index);
            }
        }

        public static void LoadMusic()
        {
            MusicList.Clear();

            if (File.Exists($"{Client.Instance.GetUoFilePath()}\\Music\\Digital\\Config.txt"))
            {
                string[] musicInfo =
                    File.ReadAllLines($"{Client.Instance.GetUoFilePath()}\\Music\\Digital\\Config.txt");

                foreach (string music in musicInfo)
                {
                    if (music.StartsWith("#"))
                    {
                        continue;
                    }

                    string[] parsedMusic = music.Split(' ');

                    try
                    {
                        MusicList.Add(new Music
                        {
                            Id = Convert.ToInt32(parsedMusic[0]),
                            Name = parsedMusic[1].Split(',')[0],
                            Loop = parsedMusic[1].Contains(",") && parsedMusic[1].Split(',')[1].Equals("loop")
                        });
                    }
                    catch
                    {
                        // ignored, just don't load that line
                    }
                }
            }
            else
            {
                MusicList.Add(new Music
                {
                    Id = 0,
                    Name = "oldult01",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 1,
                    Name = "create1",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 2,
                    Name = "dragflit",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 3,
                    Name = "oldult02",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 4,
                    Name = "oldult03",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 5,
                    Name = "oldult04",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 6,
                    Name = "oldult05",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 7,
                    Name = "oldult06",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 8,
                    Name = "stones2",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 9,
                    Name = "britain1",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 10,
                    Name = "britain2",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 11,
                    Name = "bucsden",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 12,
                    Name = "jhelom",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 13,
                    Name = "lbcastle",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 14,
                    Name = "linelle",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 15,
                    Name = "magincia",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 16,
                    Name = "minoc",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 17,
                    Name = "ocllo",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 18,
                    Name = "samlethe",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 19,
                    Name = "serpents",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 20,
                    Name = "skarabra",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 21,
                    Name = "trinsic",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 22,
                    Name = "vesper",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 23,
                    Name = "wind",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 24,
                    Name = "yew",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 25,
                    Name = "cave01",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 26,
                    Name = "dungeon9",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 27,
                    Name = "forest_a",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 28,
                    Name = "intown01",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 29,
                    Name = "jungle_a",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 30,
                    Name = "mountn_a",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 31,
                    Name = "plains_a",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 32,
                    Name = "sailing",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 33,
                    Name = "swamp_a",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 34,
                    Name = "tavern01",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 35,
                    Name = "tavern02",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 36,
                    Name = "tavern03",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 37,
                    Name = "tavern04",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 38,
                    Name = "combat1",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 39,
                    Name = "combat2",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 40,
                    Name = "combat3",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 41,
                    Name = "approach",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 42,
                    Name = "death",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 43,
                    Name = "victory",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 44,
                    Name = "btcastle",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 45,
                    Name = "nujelm",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 46,
                    Name = "dungeon2",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 47,
                    Name = "cove",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 48,
                    Name = "moonglow",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 49,
                    Name = "zento",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 50,
                    Name = "tokunodungeon",
                    Loop = false
                });


                MusicList.Add(new Music
                {
                    Id = 51,
                    Name = "Taiko",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 52,
                    Name = "dreadhornarea",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 53,
                    Name = "elfcity",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 54,
                    Name = "grizzledungeon",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 55,
                    Name = "melisandeslair",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 56,
                    Name = "paroxysmuslair",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 57,
                    Name = "gwennoconversation",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 58,
                    Name = "goodendgame",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 59,
                    Name = "goodvsevil",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 60,
                    Name = "greatearthserpents",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 61,
                    Name = "humanoids_u9",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 62,
                    Name = "minocnegative",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 63,
                    Name = "paws",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 64,
                    Name = "selimsbar",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 65,
                    Name = "serpentislecombat_u7",
                    Loop = false
                });

                MusicList.Add(new Music
                {
                    Id = 66,
                    Name = "valoriaships",
                    Loop = false
                });
            }
        }

        public static void LoadSounds()
        {
            SoundList.Clear();

            for (int i = 0; i <= 0xFFE; ++i)
            {
                if (Ultima.Sounds.IsValidSound(i, out string wavName))
                {
                    Serial serial = Serial.Parse($"0x{i:X3}");

                    Sound sound = new Sound
                    {
                        Name = wavName,
                        Serial = serial
                    };

                    SoundList.Add(sound);
                }
            }

            SoundList = SoundList.OrderBy(s => s.Name).ToList();
        }

        public static void Save(XmlTextWriter xml)
        {
            foreach (var filter in SoundFilters)
            {
                xml.WriteStartElement("soundfilter");
                xml.WriteAttributeString("name", filter.Name);
                xml.WriteAttributeString("serial", filter.Serial.ToString());
                xml.WriteEndElement();
            }

            foreach (int id in MusicFilters)
            {
                xml.WriteStartElement("musicfilter");
                xml.WriteAttributeString("id", id.ToString());
                xml.WriteEndElement();
            }
        }

        public static void Load(XmlElement node)
        {
            ClearAll();

            try
            {
                foreach (XmlElement el in node.GetElementsByTagName("soundfilter"))
                {
                    try
                    {
                        Sound filter = new Sound
                        {
                            Name = el.GetAttribute("name"),
                            Serial = Serial.Parse(el.GetAttribute("serial")),
                        };

                        SoundFilters.Add(filter);
                    }
                    catch
                    {
                        // bad entry, ignore
                    }
                }

                foreach (XmlElement el in node.GetElementsByTagName("musicfilter"))
                {
                    if (int.TryParse(el.GetAttribute("id"), out int id))
                        MusicFilters.Add(id);
                }
            }
            catch
            {
                // must not be in the profile, move on
            }

            RedrawList();
        }

        public static void ClearAll()
        {
            SoundFilters.Clear();
            MusicFilters.Clear();
        }

        public static void RedrawList()
        {
            _soundFilterList?.SafeAction(s =>
            {
                s.BeginUpdate();
                s.Items.Clear();

                if (SoundList.Count == 0)
                {
                    LoadSounds();
                }

                foreach (Sound sound in SoundList)
                {
                    bool isFiltered = IsFilteredSound(sound.Serial, out string name);
                    s.Items.Add(sound, isFiltered);
                }

                s.EndUpdate();
            });

            _playableMusicList?.SafeAction(s =>
            {
                s.BeginUpdate();
                s.Items.Clear();

                if (MusicList.Count == 0)
                {
                    LoadMusic();
                }

                foreach (Music music in MusicList)
                {
                    s.Items.Add(music);
                }

                s.SelectedIndex = 0;
                s.EndUpdate();
            });

            _musicFilterList?.SafeAction(s =>
            {
                s.BeginUpdate();
                s.Items.Clear();

                foreach (Music music in MusicList)
                {
                    s.Items.Add(music, MusicFilters.Contains(music.Id));
                }

                s.EndUpdate();
            });
        }
    }
}