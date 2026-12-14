using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Doom.Wad;

namespace Doom;

partial class GameMount
{
	private readonly Dictionary<Lump, string> recordings = [];
	private readonly Dictionary<WadFile, Dictionary<string, Lump>> soundtracks = [];
	private static readonly string[] SequelTracks = "RUNNIN STALKS COUNTD BETWEE DOOM THE_DA SHAWN DDTBLU IN_CIT DEAD STLKS2 THEDA2 DOOM2 DDTBL2 RUNNI2 DEAD2 STLKS3 ROMERO SHAWN2 MESSAG COUNT2 DDTBL3 AMPIE THEDA3 ADRIAN MESSG2 ROMER2 TENSE SHAWN3 OPENIN EVIL ULTIMA".Split( ' ' );
	private static readonly string[] FourthEpisode = "E3M4 E3M2 E3M3 E1M5 E2M7 E2M4 E2M6 E2M5 E1M9".Split( ' ' );

	private void RegisterMusic( MountContext context, WadStack stack )
	{
		var wad = stack.Primary;
		Dictionary<string, float> gains = wad.FindLump( "TRAKINFO" ) is null ? null : new( StringComparer.OrdinalIgnoreCase );
		foreach ( var lump in wad.Music.Unique ) RegisterRecording( context, lump, gains );
		foreach ( var name in stack.MusicNames )
			if ( stack.FindLump( name ) is { } track )
				RegisterRecording( context, track, gains );
		if ( gains is null ) return;
		foreach ( var info in wad.Lumps.Where( l => l.Name == "TRAKINFO" ) )
		{
			try
			{
				using var doc = JsonDocument.Parse( info.ReadAllBytes().AsMemory().TrimEnd( (byte)0 ), new JsonDocumentOptions
				{
					CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
				} );
				if ( doc.RootElement.ValueKind != JsonValueKind.Object ) continue;
				foreach ( var entry in doc.RootElement.EnumerateObject() )
				{
					if ( entry.Value.ValueKind != JsonValueKind.Object ) continue;
					foreach ( var variant in entry.Value.EnumerateObject() )
					{
						if ( variant.NameEquals( "volume" ) )
						{
							if ( float.TryParse( variant.Value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var gain ) && float.IsFinite( gain ) && gain >= 0 )
								gains[entry.Name] = gain;
							continue;
						}
						if ( variant.Value.ValueKind != JsonValueKind.String || wad.FindLump( variant.Value.GetString() ) is not { } track || !RegisterRecording( context, track, gains ) ) continue;
						if ( !soundtracks.TryGetValue( wad, out var tracks ) ) soundtracks[wad] = tracks = new( StringComparer.OrdinalIgnoreCase );
						if ( variant.NameEquals( "MIDI" ) || !tracks.ContainsKey( entry.Name ) ) tracks[entry.Name] = track;
					}
				}
			}
			catch ( JsonException e ) { context.AddError( $"{wad.Name}: invalid TRAKINFO: {e.Message}" ); }
		}
	}

	private bool RegisterRecording( MountContext context, Lump track, Dictionary<string, float> gains )
	{
		if ( recordings.ContainsKey( track ) ) return true;
		if ( MusicLoader.From( track, gains ) is not { } loader ) return false;
		string path = $"{track.Wad.Name}/music/{ResourceName( track.Name )}";
		context.Add( ResourceType.Sound, path, loader );
		recordings[track] = loader.Path;
		return true;
	}

	internal string MapMusic( WadStack stack, string map )
	{
		string name = stack.Info( map )?.Music;
		if ( name is null )
		{
			if ( map is ['E', >= '1' and <= '9', 'M', >= '1' and <= '9'] )
			{
				name = "D_" + map;
				if ( map[1] == '4' && stack.FindLump( name ) is null )
					name = "D_" + FourthEpisode[map[3] - '1'];
			}
			else if ( map.StartsWith( "MAP", StringComparison.Ordinal ) && int.TryParse( map.AsSpan( 3 ), out int n ) && n >= 1 && n <= SequelTracks.Length )
				name = "D_" + SequelTracks[n - 1];
		}
		return MusicRecording( stack, name );
	}

	internal string MusicRecording( WadStack stack, string name )
	{
		if ( name is null || stack.FindLump( name ) is not { } score ) return null;
		if ( recordings.TryGetValue( score, out var direct ) ) return direct;
		if ( soundtracks.Count == 0 ) return null;

		var hash = Convert.ToHexString( SHA1.HashData( score.ReadAllBytes() ) );
		foreach ( var wad in stack.Wads )
			if ( soundtracks.TryGetValue( wad, out var tracks ) && tracks.TryGetValue( hash, out var track ) ) return recordings[track];
		if ( GetWads( "extras" ) is { } extras && soundtracks.TryGetValue( extras.Primary, out var shared ) && shared.TryGetValue( hash, out var recording ) )
			return recordings[recording];
		return null;
	}
}
