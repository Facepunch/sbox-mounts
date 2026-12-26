using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>The recordings for one occasion. Everyone with the same voice shares it, so that they don't repeat each other.</summary>
/// <param name="chance">How often the game says something at all, as a fraction.</param>
/// <param name="interval">The time until it may be said again, in seconds.</param>
internal sealed class NpcVoicePhrase( float chance, (float Min, float Max) interval, (string Path, float Likelihood)[] barks )
{
	int _last = -1;

	public float Chance => chance;
	public (float Min, float Max) Interval => interval;
	public (string Path, float Likelihood)[] Barks => barks;

	/// <summary>Returns the path of a recording that was not the last one.</summary>
	/// <param name="random">From 0 to 1.</param>
	public string Pick( float random )
	{
		if ( barks.Length == 1 ) return barks[0].Path;
		float total = 0;
		for ( int i = 0; i < barks.Length; i++ )
			if ( i != _last ) total += barks[i].Likelihood;
		float left = random * total;
		int picked = -1;
		for ( int i = 0; i < barks.Length; i++ )
		{
			if ( i == _last ) continue;
			picked = i;
			left -= barks[i].Likelihood;
			if ( left < 0 ) break;
		}
		_last = picked;
		return barks[picked].Path;
	}
}

/// <summary>What one voice of the game says, from Packages.bin. An occasion it has nothing for is null.</summary>
internal sealed class NpcVoiceBox
{
	public NpcVoicePhrase Spotted { get; private init; }
	public NpcVoicePhrase Lost { get; private init; }
	public NpcVoicePhrase Idle { get; private init; }
	public NpcVoicePhrase Attack { get; private init; }
	public NpcVoicePhrase Pain { get; private init; }
	public NpcVoicePhrase Death { get; private init; }

	/// <summary>The paths of the voices that an avatar can have. Each enemy has one of them.</summary>
	public static string[] PathsOf( PackagesBin packages, string avatar )
	{
		PropertyNode variants = null;
		string variantsFolder = null, single = null;
		foreach ( var path in packages.Lineage( avatar ) )
		{
			var properties = PropertyNode.Parse( packages.ReadText( path ) );
			// An empty list is there to undo an inherited one.
			if ( variants is null && properties["VoiceBoxVariants"] is { } list ) (variants, variantsFolder) = (list, PackagesBin.FolderOf( path ));
			if ( single is null && properties["VoiceBox"]?.Value is { } value && PropertyNode.IsSet( value ) ) single = PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), value );
		}
		var paths = variants?.Children.Where( x => PropertyNode.IsSet( x.Value ) ).Select( x => PackagesBin.ResolvePath( variantsFolder, x.Value ) ).Where( packages.Contains ).ToArray() ?? [];
		if ( paths.Length > 0 ) return paths;
		return single is not null && packages.Contains( single ) ? [single] : [];
	}

	/// <param name="exists">Whether the game has a recording. Not all languages have all of them.</param>
	public static NpcVoiceBox Read( PackagesBin packages, string path, Func<string, bool> exists )
	{
		var lineage = packages.Lineage( path ).Select( x => (Folder: PackagesBin.FolderOf( x ), Phrases: PropertyNode.Parse( packages.ReadText( x ) )["Phrases"]) ).Where( x => x.Phrases is not null ).ToList();
		return new()
		{
			// Some only have one of these, and in the game both are for the same moment.
			Spotted = Find( "PLAYER_SPOTTED", "ENEMY_SPOTTED" ),
			// Nobody has lines for the first, and the second is for when they go and look.
			Lost = Find( "ALL_CLEAR", "INVESTIGATING" ),
			Idle = Find( "IDLE", "INVESTIGATING" ),
			Attack = Find( "ATTACK", "ATTACK_SCREAM" ),
			Pain = Find( "PAIN" ),
			Death = Find( "DEATH" )
		};

		NpcVoicePhrase Find( params string[] names ) => names.Select( ReadPhrase ).FirstOrDefault( x => x is not null );

		NpcVoicePhrase ReadPhrase( string name )
		{
			(string Path, float Likelihood)[] barks = null;
			float? chance = null;
			(float, float)? interval = null;
			foreach ( var (folder, phrases) in lineage )
			{
				if ( phrases[name] is not { } phrase ) continue;
				chance ??= phrase["speakChance"]?.Number;
				interval ??= phrase["speakInterval"]?.Range;
				if ( barks is not null || phrase["barkSelectors"] is not { } selectors ) continue;
				// Those with a filter are for special events, such as a weapon that jams.
				barks = selectors.Children.Where( x => !PropertyNode.IsSet( x["filter"]?.Value ) && !PropertyNode.IsSet( x["targetType"]?.Value ) )
					.SelectMany( x => x["barks"]?.Children ?? [] ).Where( x => PropertyNode.IsSet( x["bark"]?.Value ) )
					.Select( x => (Path: PackagesBin.ResolvePath( folder, x["bark"].Value ), Likelihood: x["likelihood"]?.Number ?? 1) )
					.Where( x => x.Likelihood > 0 && exists( x.Path ) ).ToArray();
			}
			return barks is { Length: > 0 } ? new( chance ?? 1, interval ?? default, barks ) : null;
		}
	}

	/// <summary>A voice names recordings without a bank of their own. Each of those names a bank without recordings, which says how it sounds.</summary>
	/// <param name="attributes">Those in the header of the recording.</param>
	/// <returns>The bank, and the folder that its names are relative to.</returns>
	public static (SoundBank Bank, string Folder) BankOf( PackagesBin packages, string recording, string attributes )
	{
		var properties = PropertyNode.Parse( attributes );
		var folder = PackagesBin.FolderOf( recording );
		var defaults = new List<PropertyNode>();
		if ( properties["DefaultBank"]?.Value is { } name && PropertyNode.IsSet( name ) )
		{
			var path = PackagesBin.ResolvePath( folder, name );
			folder = PackagesBin.FolderOf( path );
			defaults.AddRange( packages.Lineage( path ).Select( x => PropertyNode.Parse( packages.ReadText( x ) )["BankDefaults"] ).Where( x => x is not null ) );
		}
		float own = properties["RuntimeGain"]?.Number ?? 0;
		var gain = Range( "Gain" ) ?? (0, 0);
		return (new( [recording], (gain.Min + own, gain.Max + own), Range( "Pitch" ) ?? (1, 1), Range( "AttenuationRadii" ) ?? (2, 100), Text( "MixingGroup" ), Text( "OverrideGroup" ), 0.2f ), folder);

		(float Min, float Max)? Range( string key )
		{
			var node = defaults.Select( x => x[key] ).FirstOrDefault( x => x is not null );
			return node?.Range ?? (node?.Number is { } number ? (number, number) : null);
		}
		string Text( string key ) => defaults.Select( x => x[key]?.Value ).FirstOrDefault( PropertyNode.IsSet );
	}
}
