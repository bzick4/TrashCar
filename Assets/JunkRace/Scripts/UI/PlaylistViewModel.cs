using System;

namespace JunkRace
{
    sealed class PlaylistViewModel
    {
        internal event Action Changed;
        internal int Count => MusicPlayer.PlaylistCount;
        internal string Title(int index) => "Трек " + (index + 1) +
            (MusicPlayer.PlaylistIndex == index ? "   · играет" : "");

        internal void Bind() => MusicPlayer.PlaylistChanged += NotifyChanged;
        internal void Unbind() => MusicPlayer.PlaylistChanged -= NotifyChanged;

        internal void Play(int index) => MusicPlayer.PlayFromPlaylist(index);
        void NotifyChanged() => Changed?.Invoke();
    }
}
