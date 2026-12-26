using System;
using System.Globalization;
using EvolutionEngine.Formats;
using Quaternion = System.Numerics.Quaternion;
using Float3 = System.Numerics.Vector3;

namespace EvolutionEngine;

/// <param name="Bone">The bone it is fixed to, or null when it is skinned to the same skeleton as the body.</param>
/// <param name="Materials">Replaces materials of the mesh by part. Empty ones are kept.</param>
internal sealed record NpcPiece( string Mesh, string Bone, Float3 Position, Quaternion Rotation, float Scale, string[] Materials );

/// <summary>What the first fire mode of an enemy's weapon does.</summary>
/// <param name="FireRate">Shots per minute.</param>
/// <param name="Spread">The least that the game's enemies miss by, in degrees.</param>
/// <param name="Burst">The shortest and longest time to keep firing, in seconds.</param>
/// <param name="Range">The distances it is used from, in metres.</param>
internal sealed record NpcWeapon( string Path, float Damage, int Pellets, float FireRate, float Spread, (float Min, float Max) Burst, (float Min, float Max) Pause, (float Min, float Max) Range );

/// <summary>What Packages.bin says about an enemy.</summary>
internal sealed class NpcBlueprint
{
	/// <summary>Some enemies have no health in the packages, because it is a default in the game's code.</summary>
	public const float DefaultHealth = 100;

	readonly record struct Source( string Folder, PropertyNode Node );

	public string Avatar { get; private init; }
	/// <summary>The tag of the name in Languages.bin.</summary>
	public string NameTag { get; private init; }
	public float? Health { get; private init; }
	public float Scale { get; private init; }
	public string HeadBone { get; private init; }
	/// <summary>The body, followed by what is attached to it. The weapon is last if it has a mesh.</summary>
	public List<NpcPiece> Pieces { get; private init; }
	public NpcPiece WeaponPiece { get; private init; }
	/// <summary>The bone that holds the weapon, which can be part of the body.</summary>
	public string WeaponBone { get; private init; }
	public NpcWeapon Weapon { get; private init; }

	/// <summary>Models that are made for the same skeleton, without anything else.</summary>
	public static NpcBlueprint OfModels( string name, IEnumerable<string> meshes ) => new()
	{
		Avatar = name,
		Scale = 1,
		Pieces = meshes.Select( x => new NpcPiece( x, null, default, Quaternion.Identity, 1, [] ) ).ToList()
	};

	public static NpcBlueprint Read( PackagesBin packages, NpcDefinition definition )
	{
		if ( !packages.Contains( definition.Agent ) ) throw new InvalidDataException( $"The game has no {definition.Agent}" );
		var agent = ReadLineage( packages, definition.Agent );
		var avatarPath = definition.Avatar ?? FindPath( agent, "STANDARD" ) ?? throw new InvalidDataException( $"{definition.Agent} has no avatar" );
		var avatar = ReadLineage( packages, avatarPath );
		var body = FindPath( avatar, "Mesh" ) ?? throw new InvalidDataException( $"{avatarPath} has no mesh" );
		var pieces = new List<NpcPiece> { new( body, null, default, Quaternion.Identity, 1, ReadMaterials( avatar ) ) };
		AddAttachments( packages, avatar, pieces );
		pieces.AddRange( definition.MoreParts.Select( x => ReadPiece( packages, null, x, null ) ?? throw new InvalidDataException( $"{x} has no mesh" ) ) );

		NpcWeapon weapon = null;
		NpcPiece weaponPiece = null;
		string weaponBone = null;
		if ( FindPaths( agent, "item" ).FirstOrDefault( x => !x.Contains( "/Grenades/" ) && packages.Contains( x ) ) is { } weaponPath )
		{
			var source = ReadLineage( packages, weaponPath );
			weapon = ReadWeapon( weaponPath, source );
			weaponBone = source.Select( x => x.Node["THIRD_PERSON_ATTACHMENT"]?["MAIN_HAND"]?["BoneName"]?.Value.Trim( '"' ) ).FirstOrDefault( x => !string.IsNullOrEmpty( x ) ) ?? FindText( avatar, "WeaponBone" ) ?? "GAME_R1_WEAPON1";
			// The claws of the infested are weapons that inherit the mesh of a blade.
			if ( definition.Side != NpcSide.Infested ) weaponPiece = ReadWeaponPiece( packages, source, weaponBone );
			if ( definition.HasNewWeapon && weaponPiece is not null ) weaponPiece = weaponPiece with { Materials = [] };
			if ( weaponPiece is not null ) pieces.Add( weaponPiece );
		}

		return new()
		{
			Avatar = avatarPath,
			NameTag = FindText( avatar, "LocTag" ),
			Health = FindNumber( avatar, "MaxHealth" ),
			Scale = FindNumber( avatar, "MeshScale" ) ?? 1,
			HeadBone = FindText( avatar, "HeadBone" ),
			Pieces = pieces,
			WeaponPiece = weaponPiece,
			WeaponBone = weaponBone,
			Weapon = weapon
		};
	}

	static void AddAttachments( PackagesBin packages, List<Source> avatar, List<NpcPiece> pieces )
	{
		// The nearest list replaces inherited ones, even if it is empty.
		foreach ( var (folder, node) in avatar )
		{
			if ( node["AutoSimChildren"] is not { } list ) continue;
			foreach ( var child in list.Children )
			{
				// The others are there for only some of the enemies.
				if ( (child["Chance"]?.Number ?? 255) < 255 || child["Type"]?.Value is not { Length: > 0 } type ) continue;
				if ( ReadPiece( packages, child, PackagesBin.ResolvePath( folder, type ), null ) is { } piece ) pieces.Add( piece );
			}
			return;
		}
	}

	static NpcPiece ReadWeaponPiece( PackagesBin packages, List<Source> weapon, string bone )
	{
		foreach ( var (folder, node) in weapon )
		{
			if ( node["THIRD_PERSON_ATTACHMENT"]?["MAIN_HAND"] is not { } hand || hand["Type"]?.Value is not { Length: > 0 } type ) continue;
			if ( ReadPiece( packages, hand, PackagesBin.ResolvePath( folder, type ), FindPath( weapon, "PickUpMesh" ) ) is not { } piece ) return null;
			return piece with { Bone = bone };
		}
		return null;
	}

	/// <summary>Reads something that is attached to a bone. Effects and other things without a mesh give null.</summary>
	static NpcPiece ReadPiece( PackagesBin packages, PropertyNode place, string type, string fallbackMesh )
	{
		var source = packages.Contains( type ) ? ReadLineage( packages, type ) : [];
		if ( (FindPath( source, "Mesh" ) ?? fallbackMesh) is not { } mesh || !mesh.EndsWith( ".fbx", StringComparison.Ordinal ) ) return null;
		var position = ReadNumbers( place?["LocalPosition"], 3 ) ?? [0, 0, 0];
		var rotation = ReadNumbers( place?["LocalRotation"], 4 ) ?? [0, 0, 0, 1];
		var bone = place?["BoneName"]?.Value.Trim( '"' );
		return new( mesh, string.IsNullOrEmpty( bone ) ? null : bone, new( position[0], position[1], position[2] ),
			Quaternion.Normalize( new( rotation[0], rotation[1], rotation[2], rotation[3] ) ),
			(place?["Scale"]?.Number ?? 1) * (FindNumber( source, "MeshScale" ) ?? 1), ReadMaterials( source ) );
	}

	static NpcWeapon ReadWeapon( string path, List<Source> weapon ) => new(
		path,
		FindDeepNumber( weapon, "Amount" ) ?? 0,
		(int)Math.Max( FindDeepNumber( weapon, "fireIterations" ) ?? 1, 1 ),
		FindDeepNumber( weapon, "fireRate" ) ?? 60,
		FindDeepRange( weapon, "aimError" )?.Min ?? 4,
		FindDeepRange( weapon, "burstTime" ) ?? default,
		FindDeepRange( weapon, "burstPauseTime" ) ?? default,
		FindDeepRange( weapon, "desiredAttackRange" ) ?? (10, 20) );

	static List<Source> ReadLineage( PackagesBin packages, string path )
		=> packages.Lineage( path ).Select( x => new Source( PackagesBin.FolderOf( x ), PropertyNode.Parse( packages.ReadText( x ) ) ) ).ToList();

	static string FindText( List<Source> sources, string name )
		=> sources.Select( x => FindDeep( x.Node, name, y => y.Value is { Length: > 0 } and not "{" and not "{}" ) ).FirstOrDefault( x => x is not null )?.Value.Trim( '"' );

	static float? FindNumber( List<Source> sources, string name ) => sources.Select( x => x.Node[name]?.Number ).FirstOrDefault( x => x is not null );

	static float? FindDeepNumber( List<Source> sources, string name )
		=> sources.Select( x => FindDeep( x.Node, name, y => y.Number is not null )?.Number ).FirstOrDefault( x => x is not null );

	static (float Min, float Max)? FindDeepRange( List<Source> sources, string name )
		=> sources.Select( x => ReadNumbers( FindDeep( x.Node, name, y => ReadNumbers( y, 2 ) is not null ), 2 ) ).FirstOrDefault( x => x is not null ) is { } range ? (range[0], range[1]) : null;

	static string FindPath( List<Source> sources, string name )
	{
		foreach ( var (folder, node) in sources )
			if ( FindDeep( node, name, x => x.Value is { Length: > 0 } and not "{" and not "{}" and not "\"\"" ) is { } found ) return PackagesBin.ResolvePath( folder, found.Value.Trim( '"' ) );
		return null;
	}

	/// <summary>All values of a property at any depth, in the order of the text.</summary>
	static IEnumerable<string> FindPaths( List<Source> sources, string name )
	{
		foreach ( var (folder, node) in sources )
			foreach ( var path in Search( node ) ) yield return PackagesBin.ResolvePath( folder, path );

		IEnumerable<string> Search( PropertyNode node ) => node.Children.SelectMany( x => x.Name == name && x.Value.Length > 0 ? [x.Value.Trim( '"' )] : Search( x ) );
	}

	/// <summary>Finds a property at any depth, in the order of the text.</summary>
	static PropertyNode FindDeep( PropertyNode node, string name, Func<PropertyNode, bool> accept )
	{
		foreach ( var child in node.Children )
		{
			if ( child.Name == name && accept( child ) ) return child;
			if ( FindDeep( child, name, accept ) is { } found ) return found;
		}
		return null;
	}

	static string[] ReadMaterials( List<Source> sources )
	{
		foreach ( var (folder, node) in sources )
		{
			if ( node["OverrideMaterial"] is not { } list ) continue;
			return list.Children.Select( x => x.Value.Trim( '"' ) ).Select( x => x.Length > 0 ? PackagesBin.ResolvePath( folder, x ) : null ).ToArray();
		}
		return [];
	}

	static float[] ReadNumbers( PropertyNode node, int count )
	{
		if ( node?.Value is not { } text ) return null;
		var parts = text.Trim( '{', '}' ).Split( ',' );
		var numbers = new float[count];
		if ( parts.Length != count ) return null;
		for ( int i = 0; i < count; i++ )
			if ( !float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i] ) ) return null;
		return numbers;
	}
}
