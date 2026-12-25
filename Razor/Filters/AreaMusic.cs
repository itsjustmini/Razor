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
using System.Drawing;
using System.IO;

namespace Assistant.Filters
{
    /// <summary>
    /// Plays the music of the town or dungeon the player is in, for servers that do not (always) do that
    /// </summary>
    public static class AreaMusic
    {
        // Not a track, makes the client stop the music. OSI sends the same.
        public const ushort StopTrack = 0x0FFF;

        private const ushort UnknownTrack = 0x0FFE; // the client does not have it, so it plays nothing

        private static readonly TimeSpan LeaveDelay = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan LoginDelay = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan RepeatDelay = TimeSpan.FromSeconds(1);

        private class Area
        {
            public ushort Track;
            public int[] Maps;
            public Rectangle Bounds;
        }

        private static List<Area> _areas;

        private static ushort? _track; // of the area the player is in
        private static bool _playing; // what is playing now was started here
        private static ushort? _serverTrack; // what is playing now was started by the server
        private static ushort? _clientTrack; // the last one sent to the client, null when that is not known
        private static bool _loggedIn;
        private static Timer _leaveTimer;
        private static Timer _loginTimer;
        private static Timer _repeatTimer; // for tracks the client does not loop

        private static List<Area> LoadAreas(string path)
        {
            List<Area> areas = new List<Area>();

            if (!File.Exists(path))
                return areas;

            ushort track = 0;
            int[] maps = null;

            foreach (string text in File.ReadAllLines(path))
            {
                string line = text.Trim();

                if (line.Length == 0 || line.StartsWith("#"))
                    continue;

                try
                {
                    if (line.StartsWith("["))
                    {
                        maps = null; // skip the area when this line is wrong

                        string[] header = Split(line.Substring(line.IndexOf(']') + 1));
                        track = ushort.Parse(header[0]);
                        maps = Array.ConvertAll(header[1].Split(','), int.Parse);
                    }
                    else if (maps != null)
                    {
                        int[] rect = Array.ConvertAll(Split(line), int.Parse);

                        areas.Add(new Area
                        {
                            Track = track,
                            Maps = maps,
                            Bounds = new Rectangle(rect[0], rect[1], rect[2], rect[3])
                        });
                    }
                }
                catch
                {
                    // ignored, just don't load that line
                }
            }

            return areas;
        }

        private static string[] Split(string text)
        {
            return text.Split(new[] {' ', '\t'}, StringSplitOptions.RemoveEmptyEntries);
        }

        private static ushort? FindTrack(int x, int y, int map)
        {
            if (_areas == null)
                _areas = LoadAreas(Path.Combine(Config.GetInstallDirectory(), "areamusic.def"));

            Area found = null;

            foreach (Area area in _areas)
            {
                if (area.Bounds.Contains(x, y) && Array.IndexOf(area.Maps, map) >= 0 &&
                    (found == null || Size(area) < Size(found)))
                    found = area;
            }

            return found?.Track;
        }

        private static int Size(Area area)
        {
            return area.Bounds.Width * area.Bounds.Height;
        }

        /// <summary>
        /// A character is logging in, wait until the client is ready for music
        /// </summary>
        public static void OnLoginStart()
        {
            _loggedIn = false;
            _track = null;
            _playing = false;
            _serverTrack = null;
            _clientTrack = null;
            StopTimer(ref _leaveTimer);
            StopTimer(ref _loginTimer);
            StopTimer(ref _repeatTimer);
        }

        public static void OnLoginComplete()
        {
            if (_loggedIn || _loginTimer != null)
                return;

            _loginTimer = Timer.DelayedCallback(LoginDelay, () =>
            {
                _loginTimer = null;
                _loggedIn = true;
                Update();
            });
            _loginTimer.Start();
        }

        /// <summary>
        /// Send music to the client. The OSI client ignores another track in the first 10 seconds of the one that
        /// is playing, and then also ignores that track later because it thinks it is playing. It does not do that
        /// after a stop.
        /// </summary>
        public static void SendToClient(ushort track)
        {
            if (Client.IsOSI && track < StopTrack && track != _clientTrack && _clientTrack != StopTrack)
            {
                // The client ignores a stop as well when nothing was sent before, but the music of
                // the login screen can still be playing then
                if (_clientTrack == null)
                    Client.Instance.SendToClient(new PlayMusic(UnknownTrack));

                Client.Instance.SendToClient(new PlayMusic(StopTrack));
            }

            Client.Instance.SendToClient(new PlayMusic(track));

            // Higher numbers are short tracks that play over the music, the client handles those apart
            if (track < StopTrack || (track == StopTrack && _clientTrack != null))
                _clientTrack = track;
        }

        /// <summary>
        /// The server started or stopped music itself. Its music is left alone, but when it stops the music
        /// inside an area the music of that area plays on.
        /// </summary>
        /// <returns>true if the client should not get to see it</returns>
        public static bool OnServerMusic(ushort track)
        {
            if (track != StopTrack)
            {
                OnOtherMusic();
                _serverTrack = track;
                return false;
            }

            if (_track == null || _leaveTimer != null)
            {
                // Outside, or just left. Start again when the player comes back.
                StopTimer(ref _leaveTimer);
                _track = null;
                OnOtherMusic();
                return false;
            }

            if (!_playing)
            {
                _playing = true;
                Play(_track.Value);
            }

            return true;
        }

        /// <summary>
        /// Something else than the music of the area is playing now
        /// </summary>
        public static void OnOtherMusic()
        {
            _playing = false;
            _serverTrack = null;
            StopTimer(ref _repeatTimer);
        }

        /// <summary>
        /// The music filter was switched on or off, or tracks were added or removed
        /// </summary>
        public static void OnFilterChanged()
        {
            if (_track != null && SoundMusicManager.IsFilteredMusic(_track.Value))
                Leave();

            if (_serverTrack != null && SoundMusicManager.IsFilteredMusic(_serverTrack.Value))
                StopServerMusic();

            Update();
        }

        /// <summary>
        /// Play the music of the area instead of what the server started, or nothing when there is none
        /// </summary>
        public static void StopServerMusic()
        {
            if (!OnServerMusic(StopTrack))
                SendToClient(StopTrack);
        }

        /// <summary>
        /// The option was switched on or off
        /// </summary>
        public static void OnOptionChanged()
        {
            if (Config.GetBool("PlayAreaMusic"))
                Update();
            else
                Leave();
        }

        public static void Update()
        {
            if (World.Player != null)
                Update(World.Player.Map);
        }

        public static void Update(int map)
        {
            if (!_loggedIn || World.Player == null || !Config.GetBool("PlayAreaMusic"))
                return;

            ushort? track = FindTrack(World.Player.Position.X, World.Player.Position.Y, map);

            if (track != null && SoundMusicManager.IsFilteredMusic(track.Value))
                track = null;

            if (track == null)
            {
                // There are gaps in the areas, and players walk along the edges, so do not stop right away
                if (_track != null && _leaveTimer == null)
                {
                    _leaveTimer = Timer.DelayedCallback(LeaveDelay, Leave);
                    _leaveTimer.Start();
                }

                return;
            }

            StopTimer(ref _leaveTimer);

            if (track == _track)
                return;

            _track = track;
            _playing = true;
            Play(track.Value);
        }

        private static void Leave()
        {
            StopTimer(ref _leaveTimer);
            _track = null;

            if (_playing && World.Player != null)
                SendToClient(StopTrack);

            OnOtherMusic();
        }

        private static void Play(ushort track)
        {
            _serverTrack = null;
            SendToClient(track);
            RepeatAtEnd(track);

            if (Config.GetBool("ShowMusicInfo"))
            {
                World.Player.SendMessage(
                    $"Playing Area Music: '{SoundMusicManager.GetMusicName(track, out bool loop)}' (id: '{track}' loop: '{loop}')");
            }
        }

        private static void RepeatAtEnd(ushort track)
        {
            StopTimer(ref _repeatTimer);

            SoundMusicManager.GetMusicName(track, out bool loop);

            if (loop)
                return;

            TimeSpan length = SoundMusicManager.GetMusicLength(track);

            if (length == TimeSpan.Zero)
                return;

            _repeatTimer = Timer.DelayedCallback(length + RepeatDelay, () =>
            {
                _repeatTimer = null;

                if (!_playing || World.Player == null)
                    return;

                // The client may ignore a track that it thinks is still playing
                SendToClient(StopTrack);
                SendToClient(track);
                RepeatAtEnd(track);
            });
            _repeatTimer.Start();
        }

        private static void StopTimer(ref Timer timer)
        {
            timer?.Stop();
            timer = null;
        }
    }
}
