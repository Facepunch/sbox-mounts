using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>
/// A weapon's numbers. The first of its Behaviors is the main fire mode. Alternate modes come after it, and
/// both list the same keys, so searching the whole text for one can find the wrong mode or an AI preference.
/// </summary>
internal sealed class WeaponStats
{
	/// <summary>Projectile weapons don't say how far they reach, so they get the range of the game's other guns.</summary>
	const float DefaultRange = 300;

	readonly string _path;
	readonly PackagesBin _packages;
	readonly List<(string Path, PropertyNode Properties)> _lineage;
	readonly (string Path, PropertyNode Properties)[] _mainModes;
	readonly List<(string Path, PropertyNode Properties)> _projectile = [];

	public WeaponStats( PackagesBin packages, string path )
	{
		_path = path;
		_packages = packages;
		_lineage = ReadLineage( path );
		_mainModes = _lineage.Select( x => (x.Path, x.Properties["Behaviors"]?.Children.FirstOrDefault()) ).Where( x => x.Item2 is not null ).ToArray();
		if ( FireType.Contains( "Projectile" ) && Find( "fire", "projectileType" ) is { } projectile )
			_projectile = ReadLineage( Resolve( projectile ) );
	}

	/// <summary>
	/// Damage per pellet. A mode that launches projectiles has a placeholder, and the projectile the real number.
	/// </summary>
	public float Damage => FromProjectile( "AttackData", "Amount" ) ?? Find( "impact", "AttackData", "Amount" )?.Node.Number ?? throw Missing( "damage" );
	public int Pellets => Math.Max( 1, (int)(Find( "fire", "fireIterations" )?.Node.Number ?? 1) );
	public int ClipSize => (int)(Find( "AmmoClipSize" )?.Node.Number ?? throw Missing( "magazine size" ));
	/// <summary>Seconds to reload, or to load one shell if <see cref="LoadsShells"/>.</summary>
	public float ReloadTime => Find( "state", "reloadTime" )?.Node.Number ?? throw Missing( "reload time" );
	public bool LoadsShells => Find( "state", "AmmoTakenPerReload" )?.Node.Number == 1;
	/// <summary>Seconds between shots, including the time to charge one.</summary>
	public float FireDelay
	{
		get
		{
			float rate = Find( "state", "fireRate" )?.Node.Number ?? throw Missing( "fire rate" );
			float charge = StateType.Contains( "Charged" ) ? Find( "state", "ChargeTime" )?.Node.Number ?? 0 : 0;
			if ( rate <= 0 && charge <= 0 ) throw Missing( "usable fire rate" );
			return charge + (rate > 0 ? 60 / rate : 0);
		}
	}
	public bool Automatic => StateType.Contains( "Automatic" ) && !StateType.Contains( "SemiAutomatic" );
	/// <summary>Range in metres.</summary>
	public float Range => Find( "fire", "traceDistance" )?.Node.Number ?? DefaultRange;

	/// <summary>How often a hit has a status effect. More than 1 is more than one effect in the game.</summary>
	public float StatusChance => FromProjectile( "AttackData", "ProcChance" ) ?? Find( "impact", "AttackData", "ProcChance" )?.Node.Number ?? 0;
	/// <summary>How much of the damage is from cutting, from 0 to 1.</summary>
	public float SlashShare => FromProjectile( "AttackData", "DT_SLASH" ) ?? Find( "impact", "AttackData", "DT_SLASH" )?.Node.Number ?? 0;

	/// <summary>Where the game's language file has the weapon's name.</summary>
	public string NameTag => Find( "LocalizeTag" )?.Node.Value;

	/// <summary>The explosion at the end of a projectile's flight, or 0 when it has none.</summary>
	public float ExplosionDamage => FromProjectile( "ExplosiveAttack", "Amount" ) ?? 0;
	/// <summary>In metres.</summary>
	public float ExplosionRadius => FromProjectile( "DamageRadius" ) ?? 0;
	/// <summary>In metres per second.</summary>
	public float ProjectileSpeed => FromProjectile( "KinematicInitialSpeed" ) ?? 0;
	public bool ProjectileFalls => FromProjectile( "KinematicGravity" ) > 0;
	public float ProjectileScale => FromProjectile( "MeshScale" ) ?? 1;
	/// <summary>The projectile's entry in Packages.bin, or null when the weapon hits at once.</summary>
	public string ProjectilePath => _projectile.Count > 0 ? _projectile[0].Path : null;
	/// <summary>The projectile's model in the game, or null.</summary>
	public string ProjectileModel => First( _projectile, "Mesh" ) is { } mesh ? Resolve( mesh ) : null;

	/// <summary>What the projectile sounds like when it explodes, or null.</summary>
	public string ExplosionSound => First( _projectile, "DieSound" ) is { } sound ? Resolve( sound ) : null;

	/// <summary>What a hit looks like, by material, or null. A projectile has its own.</summary>
	public string HitEffect => (First( _projectile, "HitEffect" ) ?? Find( "impact", "hitEffect" )) is { } effect ? Resolve( effect ) : null;

	internal string FireType => Find( "fire:Type" )?.Node.Value ?? "";
	internal string StateType => Find( "state:Type" )?.Node.Value ?? "";

	List<(string, PropertyNode)> ReadLineage( string path ) => _packages.Lineage( path ).Select( x => (x, PropertyNode.Parse( _packages.ReadText( x ) )) ).ToList();

	/// <summary>A name is relative to the asset that mentions it, which can be a parent.</summary>
	static string Resolve( (string Path, PropertyNode Node) name ) => PackagesBin.ResolvePath( PackagesBin.FolderOf( name.Path ), name.Node.Value );

	float? FromProjectile( params string[] keys ) => First( _projectile, keys )?.Node.Number;

	/// <summary>Looks in the main fire mode, whose fire, impact and state blocks are named after their type, and then in the weapon itself.</summary>
	(string Path, PropertyNode Node)? Find( params string[] keys )
	{
		if ( keys.Length == 1 ) return First( _mainModes, keys ) ?? First( _lineage, keys );
		foreach ( var (path, mode) in _mainModes )
		{
			foreach ( var block in mode.Children.Where( x => x.Value == "{" && x.Name?.StartsWith( keys[0] + ":" ) == true ) )
			{
				if ( First( [(path, block)], keys[1..] ) is { } found ) return found;
			}
		}
		return null;
	}

	/// <summary>The value nearest to the asset itself, as an asset repeats only the properties it changes.</summary>
	static (string Path, PropertyNode Node)? First( IEnumerable<(string Path, PropertyNode Properties)> lineage, params string[] keys )
	{
		foreach ( var (path, properties) in lineage )
		{
			var node = keys.Aggregate( properties, ( x, key ) => x?[key] );
			if ( !string.IsNullOrEmpty( node?.Value ) && node.Value != "\"\"" ) return (path, node);
		}
		return null;
	}

	InvalidDataException Missing( string what ) => new( $"{_path} has no {what}" );
}
