using System;
using System.Collections.Generic;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

/// <summary>
/// UE2 <c>SoundGroup</c> (a list of sounds, one picked at random) and <c>ProceduralSound</c> (one sound with pitch and
/// volume variation) objects. They hold no audio of their own, so they are not mounted as sounds; games look them up
/// with <see cref="SoundGroupSamples"/> to build a sound event from the samples they play. Killing Floor's Zed voices are
/// all groups (<c>KF_EnemiesFinalSnd.Clot_Pain</c> picks one of <c>KF_BaseClot.Pain.Clot_Pain1</c>..<c>10</c>).
/// </summary>
public abstract partial class GameMount
{
	readonly Dictionary<string, (string File, UnrealPackage Package, UnrealPackage.Export Export, string Owner)> soundGroups = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Called while registering packages: remember a group by its would-be sound path.</summary>
	void AddSoundGroup( string soundPath, string file, UnrealPackage package, UnrealPackage.Export export, string owner ) =>
		soundGroups.TryAdd( soundPath, (file, package, export, owner) );

	/// <summary>
	/// The samples a sound group or procedural sound plays, as mount sound paths without extension
	/// (<c>sounds/KF_BaseClot/Pain/Clot_Pain1</c>), following nested groups. Null when the path names no group.
	/// </summary>
	internal string[] SoundGroupSamples( string soundPath )
	{
		var key = StripExtension( soundPath );
		if ( !soundGroups.ContainsKey( key ) && (key = FindGroupIgnoringGroup( key )) is null ) return null;
		var samples = new List<string>();
		Collect( key, 0 );
		return samples.ToArray();

		void Collect( string path, int depth )
		{
			if ( depth > 4 || !soundGroups.TryGetValue( path, out var group ) ) { if ( depth > 0 ) samples.Add( path ); return; }
			foreach ( var member in ReadMembers( group.File, group.Package, group.Export, group.Owner ) ) Collect( member, depth + 1 );
		}
	}

	Dictionary<string, string> groupsByPackageAndName;

	/// <summary>
	/// Scripts may leave out an object's group (<c>KF_EnemiesFinalSnd.Clot_Pain</c> is really
	/// <c>KF_EnemiesFinalSnd.clot.Clot_Pain</c>); UE2 still finds it by package and name, so do the same.
	/// </summary>
	string FindGroupIgnoringGroup( string path )
	{
		if ( groupsByPackageAndName is null )
		{
			groupsByPackageAndName = new( StringComparer.OrdinalIgnoreCase );
			foreach ( var full in soundGroups.Keys ) groupsByPackageAndName.TryAdd( PackageAndName( full ), full );
		}
		return groupsByPackageAndName.GetValueOrDefault( PackageAndName( path ) );

		// sounds/Package/[Group/]Name -> Package|Name
		static string PackageAndName( string p )
		{
			var parts = p.Split( '/' );
			return parts.Length < 3 ? p : $"{parts[1]}|{parts[^1]}";
		}
	}

	static string StripExtension( string path ) => path.EndsWith( ".vsnd", StringComparison.OrdinalIgnoreCase ) ? path[..^5] : path;

	List<string> ReadMembers( string file, UnrealPackage package, UnrealPackage.Export export, string owner )
	{
		var members = new List<string>();
		using var stream = files.OpenRead( file );
		using var reader = new ExportReader( stream, package, export );
		bool tagged = false;
		while ( reader.ReadTag( out var tag ) )
		{
			if ( tag.Name == "Sounds" ) { tagged = true; foreach ( var reference in reader.ReadArray( tag, reader.ReadIndex ) ) Add( reference ); }
			else if ( tag.Name == "BaseSound" ) { tagged = true; Add( reader.ReadIndex() ); }
			stream.Position = tag.End;
		}
		// A SoundGroup serializes its sound list natively after the (empty) property list: a compact count, then one
		// compact object reference per sound.
		if ( !tagged && package.ClassName( export ) == "SoundGroup" && stream.Position < reader.End )
			foreach ( var reference in reader.ReadArray( 1, reader.ReadIndex ) ) Add( reference );
		return members;

		// An export lives under this package's sound folder; an import's path already starts with its own package.
		void Add( int reference )
		{
			if ( reference != 0 ) members.Add( $"sounds/{package.ObjectPath( reference, owner )}" );
		}
	}
}
