using System;
using System.Collections.Generic;

namespace Acrol.Core.Model
{
    /// <summary>A station as described by its manifest. See spec/station-pack-v1.md for the meaning of each field.</summary>
    public sealed class StationPack
    {
        public string SpecVersion { get; internal set; } = "";
        public string Id { get; internal set; } = "";
        public string Name { get; internal set; } = "";
        public string? ShortName { get; internal set; }
        public string? Version { get; internal set; }
        public string? Tagline { get; internal set; }
        public string? Frequency { get; internal set; }
        public string? Genre { get; internal set; }
        public string? Language { get; internal set; }
        public IReadOnlyList<string> Authors { get; internal set; } = Array.Empty<string>();
        public string Logo { get; internal set; } = "";
        public string? LogoSmall { get; internal set; }
        public string? LogoMono { get; internal set; }

        /// <summary>Where the audio comes from. "local" is the only value in version 1.</summary>
        public string SourceType { get; internal set; } = "local";

        public IReadOnlyList<Host> Hosts { get; internal set; } = Array.Empty<Host>();
        public IReadOnlyList<Track> Tracks { get; internal set; } = Array.Empty<Track>();
        public IReadOnlyList<Segment> Segments { get; internal set; } = Array.Empty<Segment>();
        public IReadOnlyList<Ident> Idents { get; internal set; } = Array.Empty<Ident>();
        public IReadOnlyList<Ad> Ads { get; internal set; } = Array.Empty<Ad>();
        public GameContent GameContent { get; internal set; } = new GameContent();
        public Rotation Rotation { get; internal set; } = new Rotation();

        /// <summary>Present in packs made by "acrol build", absent in source packs.</summary>
        public BuildInfo? Build { get; internal set; }

        public bool IsBuilt => Build != null;
    }

    public sealed class Host
    {
        public string Id { get; internal set; } = "";
        public string Name { get; internal set; } = "";
    }

    /// <summary>What every audio entry of a pack has in common.</summary>
    public abstract class AudioItem
    {
        public string Id { get; internal set; } = "";
        public string File { get; internal set; } = "";
        public double GainDb { get; internal set; }
        public double Weight { get; internal set; } = 1;

        /// <summary>Computed by "acrol build".</summary>
        public int? DurationMs { get; internal set; }

        /// <summary>Computed by "acrol build".</summary>
        public double? LoudnessLufs { get; internal set; }

        /// <summary>Computed by "acrol build".</summary>
        public double? TruePeakDb { get; internal set; }

        /// <summary>Where the sound starts in its author's file. Null lets "acrol build" cut the silence there. Source packs only.</summary>
        public int? TrimStartMs { get; internal set; }

        /// <summary>Where the sound ends in its author's file. Null lets "acrol build" cut the silence there. Source packs only.</summary>
        public int? TrimEndMs { get; internal set; }

        /// <summary>How long the sound takes to come up from nothing, evenly. Source packs only.</summary>
        public int FadeInMs { get; internal set; }

        /// <summary>How long the sound takes to go down to nothing, evenly. Source packs only.</summary>
        public int FadeOutMs { get; internal set; }

        /// <summary>Whether its author chose where it starts or ends, or gave it a fade.</summary>
        public bool IsShaped => TrimStartMs != null || TrimEndMs != null || FadeInMs > 0 || FadeOutMs > 0;
    }

    public sealed class Track : AudioItem
    {
        public string Title { get; internal set; } = "";
        public string Artist { get; internal set; } = "";
        public string? Album { get; internal set; }
        public int? Year { get; internal set; }

        /// <summary>Groups differently spelled artists for artist separation.</summary>
        public string? ArtistKey { get; internal set; }

        public int? IntroEndMs { get; internal set; }
        public int? OutroStartMs { get; internal set; }
    }

    public enum SegmentKind { Intro, Outro, Chatter }

    /// <summary>A clip of a host talking.</summary>
    public sealed class Segment : AudioItem
    {
        public SegmentKind Kind { get; internal set; }
        public string? Host { get; internal set; }

        /// <summary>Tracks this intro or outro belongs to. Empty: it fits any track.</summary>
        public IReadOnlyList<string> Tracks { get; internal set; } = Array.Empty<string>();

        /// <summary>Whether the clip may be played over music, where the game supports that.</summary>
        public bool Overlay { get; internal set; } = true;
    }

    public enum IdentKind { Id, Jingle, Sweeper }

    public sealed class Ident : AudioItem
    {
        public IdentKind Kind { get; internal set; }
    }

    public sealed class Ad : AudioItem
    {
    }

    /// <summary>Content the player's own game may add to the station.</summary>
    public sealed class GameContent
    {
        public bool Ads { get; internal set; }
        public bool News { get; internal set; }
    }

    /// <summary>Wishes about scheduling. Null: the backend decides.</summary>
    public sealed class Rotation
    {
        public int? NoRepeatWindow { get; internal set; }
        public int? ArtistSeparation { get; internal set; }
        public int? CrossfadeMs { get; internal set; }
        public int? BreakEveryTracksMin { get; internal set; }
        public int? BreakEveryTracksMax { get; internal set; }
        public int? BreakMaxAds { get; internal set; }
        public double? IntroProbability { get; internal set; }
        public double? OutroProbability { get; internal set; }
        public double? ChatterProbability { get; internal set; }
        public double? SweeperProbability { get; internal set; }
    }

    public sealed class BuildInfo
    {
        public string Tool { get; internal set; } = "";
        public string ToolVersion { get; internal set; } = "";
        public string Date { get; internal set; } = "";
        public string ContentHash { get; internal set; } = "";
        public double LoudnessTargetLufs { get; internal set; }
    }
}
