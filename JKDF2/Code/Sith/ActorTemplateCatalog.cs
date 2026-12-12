using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

/// <summary>Resolved Sith Engine actor template parsed from static.jkl and level .jkl TEMPLATES sections.</summary>
public sealed record SithActorTemplate(
	string Name,
	string BasedOn,
	string Model3do,
	string Puppet,
	string AiClass,
	string SoundClass,
	string Cog,
	float Health,
	float MaxHealth,
	float MaxVel,
	float MaxRotVel,
	float MaxThrust,
	float SurfDrag,
	float AirDrag,
	float JumpSpeed,
	float Size,
	float MoveSize,
	Vector3 FireOffset,
	Vector3 EyeOffset,
	float MinHeadPitch,
	float MaxHeadPitch,
	string Weapon,
	string Weapon2,
	string Explode,
	uint ActorFlags,
	uint PhysFlags,
	uint ThingFlags )
{
	/// <summary>
	/// Computes steady-state ground speed in JKU/s matching OpenJKDF2 sithAI_idk_msgarrived_target + sithPhysics_ApplyDrag.
	/// </summary>
	public float SteadySpeedJku( float aiMoveSpeed )
	{
		float drag = SurfDrag > 0.05f ? SurfDrag : 3f;
		float thrust = MaxThrust > 0.05f ? MaxThrust : 0.8f;
		return (thrust * aiMoveSpeed) / drag;
	}

	public bool IsFlying => (PhysFlags & 0x2000u) != 0u;
	public bool IsImmobile => (ActorFlags & 0x40000u) != 0u;
	public bool ExplodesOnDeath => (ActorFlags & 0x20u) != 0u;
	public bool CanRotateHead => (ActorFlags & 0x1u) != 0u || MaxHeadPitch > 0f;
	public bool DelayFire => (ActorFlags & 0x20000u) != 0u;
	public bool NoUnderwaterFire => (ActorFlags & 0x80000u) != 0u;
	public bool BreatheUnderwater => (ActorFlags & 0x40u) != 0u;
}

/// <summary>Resolved Sith Engine weapon/projectile template parsed from .jkl TEMPLATES sections.</summary>
public sealed record SithWeaponTemplate(
	string Name,
	string Model3do,
	Vector3 VelocitySith,
	float Damage,
	float MinDamage,
	float DamageDecayRate,
	uint DamageClass,
	float RangeJku,
	float Force,
	string ExplodeTemplate,
	string FleshHitTemplate,
	string SoundClass,
	uint TypeFlags,
	uint PhysFlags,
	float Mass,
	float Timer,
	float Size )
{
	public float SpeedJku => VelocitySith.Length > 1e-4f ? VelocitySith.Length : MathF.Abs( VelocitySith.y );
	public bool IsMelee => string.IsNullOrWhiteSpace( Model3do ) && RangeJku > 0f;
	public bool IsLobbed => (PhysFlags & 0x1u) != 0u || (TypeFlags & 0x40000u) != 0u;
	public bool IsDeflectable => (TypeFlags & 0x400u) != 0u;
}

/// <summary>Resolved Sith Engine explosion/impact template parsed from .jkl TEMPLATES sections.</summary>
public sealed record SithExplosionTemplate(
	string Name,
	string Sprite,
	string SoundClass,
	float Light,
	float MaxLight,
	float Timer,
	float BlastTime,
	float Damage,
	float RangeJku,
	float Force,
	uint TypeFlags );

/// <summary>Resolved Sith Engine dropped pickup/limb template parsed from .jkl TEMPLATES sections.</summary>
public sealed record SithDropTemplate(
	string Name,
	string Model3do,
	string Cog,
	float Timer,
	float Size,
	float Mass,
	float Height );

/// <summary>
/// Clean-room catalog indexing actor, weapon, explosion, and drop templates across retail .JKL files with full BasedOn inheritance.
/// </summary>
public sealed class ActorTemplateCatalog
{
	private sealed record RawTemplate( string Name, string BasedOn, Dictionary<string, string> Params );

	private readonly Dictionary<string, RawTemplate> _raw = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, Dictionary<string, string>> _resolved = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, SithActorTemplate> _actors = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, SithWeaponTemplate> _weapons = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, SithExplosionTemplate> _explosions = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, SithDropTemplate> _drops = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyDictionary<string, SithActorTemplate> Actors => _actors;
	public IReadOnlyDictionary<string, SithWeaponTemplate> Weapons => _weapons;
	public IReadOnlyDictionary<string, SithExplosionTemplate> Explosions => _explosions;
	public IReadOnlyDictionary<string, SithDropTemplate> Drops => _drops;

	public void ParseJklTemplates( byte[] data )
	{
		if ( data is null || data.Length == 0 )
			return;

		using var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII );
		bool inTemplates = false;

		while ( reader.ReadLine() is { } raw )
		{
			int commentIdx = raw.IndexOf( '#' );
			var line = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
			if ( line.Length == 0 )
				continue;

			if ( !inTemplates )
			{
				if ( line.StartsWith( "World templates", StringComparison.OrdinalIgnoreCase ) )
					inTemplates = true;
				continue;
			}

			if ( line.Equals( "end", StringComparison.OrdinalIgnoreCase ) ||
				line.StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase ) )
			{
				break;
			}

			var tokens = line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( tokens.Length < 2 )
				continue;

			string name = tokens[0];
			string basedOn = tokens[1];
			var dict = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			for ( int i = 2; i < tokens.Length; i++ )
			{
				int eq = tokens[i].IndexOf( '=' );
				if ( eq > 0 )
					dict[tokens[i][..eq]] = tokens[i][(eq + 1)..];
			}

			// First definition from static.jkl or earliest SP level wins unless a later file adds missing keys.
			if ( !_raw.TryGetValue( name, out var existing ) )
			{
				_raw[name] = new RawTemplate( name, basedOn, dict );
			}
			else
			{
				foreach ( var kv in dict )
					existing.Params.TryAdd( kv.Key, kv.Value );
			}
		}
	}

	public void BuildIndex()
	{
		_resolved.Clear();
		_actors.Clear();
		_weapons.Clear();
		_explosions.Clear();
		_drops.Clear();

		foreach ( var (name, raw) in _raw )
		{
			var props = ResolveProps( name );
			string type = GetString( props, "type" );

			if ( type.Equals( "actor", StringComparison.OrdinalIgnoreCase ) && !name.StartsWith( '_' ) )
			{
				_actors[name] = BuildActor( raw.Name, raw.BasedOn, props );
			}
			else if ( type.Equals( "weapon", StringComparison.OrdinalIgnoreCase ) && !name.StartsWith( '_' ) )
			{
				_weapons[name] = BuildWeapon( raw.Name, props );
			}
			else if ( type.Equals( "explosion", StringComparison.OrdinalIgnoreCase ) && !name.StartsWith( '_' ) )
			{
				_explosions[name] = BuildExplosion( raw.Name, props );
			}
			else if ( (type.Equals( "item", StringComparison.OrdinalIgnoreCase ) ||
				type.Equals( "corpse", StringComparison.OrdinalIgnoreCase )) &&
				!name.StartsWith( '_' ) )
			{
				_drops[name] = BuildDrop( raw.Name, props );
			}
		}
	}

	public bool TryGetActor( string name, out SithActorTemplate actor )
	{
		actor = null;
		return !string.IsNullOrWhiteSpace( name ) && _actors.TryGetValue( name, out actor );
	}

	public bool TryGetWeapon( string name, out SithWeaponTemplate weapon )
	{
		weapon = null;
		return !string.IsNullOrWhiteSpace( name ) && _weapons.TryGetValue( name, out weapon );
	}

	public bool TryGetExplosion( string name, out SithExplosionTemplate explosion )
	{
		explosion = null;
		return !string.IsNullOrWhiteSpace( name ) && _explosions.TryGetValue( name, out explosion );
	}

	public bool TryGetDrop( string name, out SithDropTemplate drop )
	{
		drop = null;
		return !string.IsNullOrWhiteSpace( name ) && _drops.TryGetValue( name, out drop );
	}

	private Dictionary<string, string> ResolveProps( string name )
	{
		if ( _resolved.TryGetValue( name, out var cached ) )
			return cached;

		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		ResolveRecursive( name, result, new HashSet<string>( StringComparer.OrdinalIgnoreCase ) );
		_resolved[name] = result;
		return result;
	}

	private void ResolveRecursive( string name, Dictionary<string, string> target, HashSet<string> visited )
	{
		if ( string.IsNullOrWhiteSpace( name ) ||
			name.Equals( "none", StringComparison.OrdinalIgnoreCase ) ||
			!visited.Add( name ) ||
			!_raw.TryGetValue( name, out var tpl ) )
		{
			return;
		}

		ResolveRecursive( tpl.BasedOn, target, visited );
		foreach ( var kv in tpl.Params )
			target[kv.Key] = kv.Value;
	}

	private static SithActorTemplate BuildActor( string name, string basedOn, Dictionary<string, string> p )
	{
		float health = GetFloat( p, "health", 40f );
		float maxHealth = GetFloat( p, "maxhealth", health );
		if ( maxHealth < health )
			maxHealth = health;

		return new SithActorTemplate(
			Name: name,
			BasedOn: basedOn,
			Model3do: CleanRef( GetString( p, "model3d" ) ),
			Puppet: CleanRef( GetString( p, "puppet" ) ),
			AiClass: CleanRef( GetString( p, "aiclass" ) ),
			SoundClass: CleanRef( GetString( p, "soundclass" ) ),
			Cog: CleanRef( GetString( p, "cog" ) ),
			Health: health,
			MaxHealth: maxHealth,
			MaxVel: GetFloat( p, "maxvel", 0.3f ),
			MaxRotVel: GetFloat( p, "maxrotvel", 200f ),
			MaxThrust: GetFloat( p, "maxthrust", 0.8f ),
			SurfDrag: GetFloat( p, "surfdrag", 3f ),
			AirDrag: GetFloat( p, "airdrag", 0.5f ),
			JumpSpeed: GetFloat( p, "jumpspeed", 1.5f ),
			Size: GetFloat( p, "size", 0.065f ),
			MoveSize: GetFloat( p, "movesize", 0.065f ),
			FireOffset: GetVec3( p, "fireoffset", Vector3.Zero ),
			EyeOffset: GetVec3( p, "eyeoffset", new Vector3( 0f, 0f, 0.037f ) ),
			MinHeadPitch: GetFloat( p, "minheadpitch", -80f ),
			MaxHeadPitch: GetFloat( p, "maxheadpitch", 80f ),
			Weapon: CleanRef( GetString( p, "weapon" ) ),
			Weapon2: CleanRef( GetString( p, "weapon2" ) ),
			Explode: CleanRef( GetString( p, "explode" ) ),
			ActorFlags: GetHex( p, "typeflags", 0u ),
			PhysFlags: GetHex( p, "physflags", 0u ),
			ThingFlags: GetHex( p, "thingflags", 0u ) );
	}

	private static SithWeaponTemplate BuildWeapon( string name, Dictionary<string, string> p )
	{
		return new SithWeaponTemplate(
			Name: name,
			Model3do: CleanRef( GetString( p, "model3d" ) ),
			VelocitySith: GetVec3( p, "vel", Vector3.Zero ),
			Damage: GetFloat( p, "damage", 10f ),
			MinDamage: GetFloat( p, "mindamage", 0f ),
			DamageDecayRate: GetFloat( p, "rate", 0f ),
			DamageClass: GetHex( p, "damageclass", 0x2u ),
			RangeJku: GetFloat( p, "range", 0f ),
			Force: GetFloat( p, "force", 0f ),
			ExplodeTemplate: CleanRef( GetString( p, "explode" ) ),
			FleshHitTemplate: CleanRef( GetString( p, "fleshhit" ) ),
			SoundClass: CleanRef( GetString( p, "soundclass" ) ),
			TypeFlags: GetHex( p, "typeflags", 0u ),
			PhysFlags: GetHex( p, "physflags", 0u ),
			Mass: GetFloat( p, "mass", 5f ),
			Timer: GetFloat( p, "timer", 10f ),
			Size: GetFloat( p, "size", 0.005f ) );
	}

	private static SithExplosionTemplate BuildExplosion( string name, Dictionary<string, string> p )
	{
		return new SithExplosionTemplate(
			Name: name,
			Sprite: CleanRef( GetString( p, "sprite" ) ),
			SoundClass: CleanRef( GetString( p, "soundclass" ) ),
			Light: GetFloat( p, "light", 0f ),
			MaxLight: GetFloat( p, "maxlight", 0f ),
			Timer: GetFloat( p, "timer", 0.5f ),
			BlastTime: GetFloat( p, "blasttime", 0.3f ),
			Damage: GetFloat( p, "damage", 0f ),
			RangeJku: GetFloat( p, "range", 0f ),
			Force: GetFloat( p, "force", 0f ),
			TypeFlags: GetHex( p, "typeflags", 0u ) );
	}

	private static SithDropTemplate BuildDrop( string name, Dictionary<string, string> p )
	{
		return new SithDropTemplate(
			Name: name,
			Model3do: CleanRef( GetString( p, "model3d" ) ),
			Cog: CleanRef( GetString( p, "cog" ) ),
			Timer: GetFloat( p, "timer", 200f ),
			Size: GetFloat( p, "size", 0.03f ),
			Mass: GetFloat( p, "mass", 5f ),
			Height: GetFloat( p, "height", 0.02f ) );
	}

	private static string GetString( Dictionary<string, string> p, string key ) =>
		p.TryGetValue( key, out var v ) ? v : string.Empty;

	private static string CleanRef( string value ) =>
		string.IsNullOrWhiteSpace( value ) || value.Equals( "none", StringComparison.OrdinalIgnoreCase ) ? string.Empty : value;

	private static float GetFloat( Dictionary<string, string> p, string key, float fallback ) =>
		p.TryGetValue( key, out var v ) && float.TryParse( v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f ) ? f : fallback;

	private static uint GetHex( Dictionary<string, string> p, string key, uint fallback )
	{
		if ( !p.TryGetValue( key, out var v ) || string.IsNullOrWhiteSpace( v ) )
			return fallback;

		if ( v.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
			return uint.TryParse( v[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hex ) ? hex : fallback;

		return uint.TryParse( v, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint dec ) ? dec : fallback;
	}

	private static Vector3 GetVec3( Dictionary<string, string> p, string key, Vector3 fallback )
	{
		if ( !p.TryGetValue( key, out var raw ) || string.IsNullOrWhiteSpace( raw ) )
			return fallback;

		var inner = raw.Trim().TrimStart( '(' ).TrimEnd( ')' );
		var parts = inner.Split( '/' );
		if ( parts.Length < 3 )
			return fallback;

		float x = float.TryParse( parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float px ) ? px : 0f;
		float y = float.TryParse( parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float py ) ? py : 0f;
		float z = float.TryParse( parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float pz ) ? pz : 0f;
		return new Vector3( x, y, z );
	}
}
