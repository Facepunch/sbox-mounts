using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>A named sound of the game, ready to play.</summary>
internal sealed record WarframeSound( SoundEvent Event, string Replaces, float FadeTime )
{
	public bool Loops { get; init; }
	/// <summary>In decibels, or null when the speed doesn't matter.</summary>
	public SpeedCurve GainCurve { get; init; }
	public SpeedCurve PitchCurve { get; init; }
	/// <summary>The one for the player who makes it, or null when there is no other.</summary>
	public WarframeSound Local { get; init; }

	public WarframeSound For( bool own ) => own ? Local ?? this : this;
}

/// <summary>The named sounds of the game. Each is made once.</summary>
internal sealed class SoundLibrary( WarframeMount mount )
{
	const string MixerFolder = "/EE/Sounds/Mixer/";
	/// <summary>In decibels. The game mixes everything quietly, which is hard to hear next to the weapons of other games.</summary>
	const float Loudness = 6;

	readonly Dictionary<string, WarframeSound> _sounds = [];
	readonly Dictionary<string, WeaponSounds> _weapons = [];
	readonly Dictionary<string, SoundSequence> _sequences = [];

	/// <summary>The sounds of a weapon by its entry in Packages.bin.</summary>
	public WeaponSounds Weapon( string path )
	{
		if ( _weapons.TryGetValue( path, out var weapon ) ) return weapon;
		return _weapons[path] = new( mount, this, path );
	}

	/// <summary>Returns null when the game has no such sequence.</summary>
	public SoundSequence Sequence( string path )
	{
		if ( path is null ) return null;
		if ( _sequences.TryGetValue( path, out var sequence ) ) return sequence;
		return _sequences[path] = SoundSequence.Read( mount.PackagesBin, path );
	}

	/// <summary>The path that an entry in Packages.bin has for a key, or inherits. Null when there is none.</summary>
	public string Value( string path, string key )
	{
		if ( string.IsNullOrEmpty( path ) || !mount.PackagesBin.Contains( path ) ) return null;
		foreach ( var entry in mount.PackagesBin.Lineage( path ) )
			if ( PropertyNode.Parse( mount.PackagesBin.ReadText( entry ) )[key]?.Value is { } value && PropertyNode.IsSet( value ) ) return PackagesBin.ResolvePath( PackagesBin.FolderOf( entry ), value );
		return null;
	}

	/// <summary>Returns null for a sound that does not exist or can't be read.</summary>
	public WarframeSound Find( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		if ( _sounds.TryGetValue( path, out var sound ) ) return sound;
		// For sounds that refer to each other.
		_sounds[path] = null;
		try { sound = Make( path ); }
		catch ( InvalidDataException e ) { Log.Warning( $"Skipping {path}: {e.Message}" ); }
		return _sounds[path] = sound;
	}

	WarframeSound Make( string path )
	{
		if ( Application.IsHeadless || SoundBank.Read( mount.ModelHeaders, path ) is not { } bank ) return null;
		var files = bank.Samples.Distinct().Select( x => bank.Loops ? SoundLoader.Read( mount, x, $"mount://{mount.Ident}{x}.loop.vsnd", true ) : SoundFile.Load( $"mount://{mount.Ident}{x}.vsnd" ) ).Where( x => x.IsValid() ).ToList();
		return files.Count > 0 ? Make( PackagesBin.FolderOf( path ), bank, files ) : null;
	}

	/// <param name="folder">Where the bank is, for the names in it.</param>
	public WarframeSound Make( string folder, SoundBank bank, List<SoundFile> files )
	{
		float gain = GroupGain( folder, bank.MixingGroup ) + Loudness;
		var (gainCurve, pitchCurve) = bank.Curves is null ? default : SpeedCurve.Read( mount.PackagesBin, bank.Curves );
		return new( new SoundEvent
		{
			Sounds = files,
			SelectionMode = SoundEvent.SoundSelectionMode.Random,
			Volume = new RangedFloat( ToVolume( gain + bank.Gain.Min ), ToVolume( gain + bank.Gain.Max ) ),
			Pitch = new RangedFloat( bank.Pitch.Min, bank.Pitch.Max ),
			DistanceAttenuation = true,
			MinDistance = bank.Radii.Min * ModelLoader.InchesPerMeter,
			Distance = MathF.Max( bank.Radii.Max, 10 ) * ModelLoader.InchesPerMeter
		}, bank.Replaces, bank.FadeTime ) { Loops = bank.Loops, GainCurve = gainCurve, PitchCurve = pitchCurve, Local = Find( bank.Local ) };
	}

	public static float ToVolume( float decibels ) => MathF.Pow( 10, decibels / 20 );

	/// <summary>Groups are linked to other groups, whose volume also counts.</summary>
	/// <param name="folder">Where the name of the group is looked for first.</param>
	float GroupGain( string folder, string group )
	{
		float gain = 0;
		var seen = new HashSet<string>();
		while ( group is not null && seen.Add( group = Resolve( group ) ) )
		{
			var lineage = mount.PackagesBin.Lineage( group ).Select( x => PropertyNode.Parse( mount.PackagesBin.ReadText( x ) ) ).ToList();
			gain += lineage.Select( x => x["Gain"]?.Number ).FirstOrDefault( x => x is not null ) ?? 0;
			group = lineage.Select( x => x["Link"]?.Value ).FirstOrDefault( PropertyNode.IsSet );
		}
		return gain;

		string Resolve( string name )
		{
			var near = PackagesBin.ResolvePath( folder, name );
			var path = mount.PackagesBin.Contains( near ) ? near : PackagesBin.ResolvePath( MixerFolder, name );
			folder = PackagesBin.FolderOf( path );
			return path;
		}
	}
}

/// <summary>Plays the sounds of one object, and ends those that a new one takes the place of.</summary>
internal sealed class SoundSource( GameObject source )
{
	readonly Dictionary<string, SoundHandle> _playing = [];

	public Vector3 Position => source.IsValid() ? source.WorldPosition : default;

	/// <param name="own">Whether the player holds what makes the sound, which then doesn't come from a place in the world.</param>
	/// <returns>Null when nothing plays.</returns>
	public SoundHandle Play( WarframeSound sound, bool own = false, float pitch = 1 )
	{
		if ( sound is null || Application.IsDedicatedServer || !source.IsValid() ) return null;
		if ( sound.Replaces is not null && _playing.Remove( sound.Replaces, out var before ) && before.IsValid() ) before.Stop( sound.FadeTime );
		var handle = source.PlaySound( sound.Event );
		if ( !handle.IsValid() ) return null;
		// It comes from the feet of a vehicle, and the vehicle itself would be in the way.
		if ( own ) (handle.SpacialBlend, handle.Occlusion) = (0, false);
		handle.Pitch *= pitch;
		if ( sound.Replaces is not null ) _playing[sound.Replaces] = handle;
		return handle;
	}
}
