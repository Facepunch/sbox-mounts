using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>The voices and their recordings. Each is read once, a recording when it is first heard.</summary>
internal static class NpcVoiceSounds
{
	static readonly FxCache<string, NpcVoiceBox[]> _avatars = new();
	static readonly FxCache<string, NpcVoiceBox> _boxes = new();
	static readonly FxCache<string, WarframeSound> _sounds = new();

	/// <summary>The voices that an enemy can have.</summary>
	public static NpcVoiceBox[] Of( WarframeMount mount, string avatar )
		=> _avatars.Get( mount, avatar, () => NpcVoiceBox.PathsOf( mount.PackagesBin, avatar ).Select( x => _boxes.Get( mount, x, () => NpcVoiceBox.Read( mount.PackagesBin, x, y => mount.ModelHeaders.Contains( y ) || mount.Voices.Contains( y ) ) ) ).ToArray() );

	/// <summary>Returns null for a recording that can't be read.</summary>
	public static WarframeSound Find( WarframeMount mount, string path ) => _sounds.Get( mount, path, () => Make( mount, path ) );

	static WarframeSound Make( WarframeMount mount, string path )
	{
		// Some are banks after all.
		if ( mount.Sounds.Find( path ) is { } sound ) return sound;
		try
		{
			bool isShared = mount.ModelHeaders.Contains( path );
			var reader = new AssetReader( isShared ? mount.ModelHeaders.Read( path ) : mount.Voices.ReadHeader( path ) );
			var header = AssetHeader.Read( ref reader );
			if ( header.Type != AssetType.Sound ) return null;
			var file = isShared ? SoundFile.Load( $"mount://{mount.Ident}{path}.vsnd" ) : mount.Voices.Load( mount, path );
			if ( !file.IsValid() ) return null;
			var (bank, folder) = NpcVoiceBox.BankOf( mount.PackagesBin, path, header.Attributes );
			return mount.Sounds.Make( folder, bank, [file] );
		}
		catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Skipping {path}: {e.Message}" );
			return null;
		}
	}
}
