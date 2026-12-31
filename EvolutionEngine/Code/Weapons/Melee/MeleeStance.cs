using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>When a player does an attack. The game has more, for walls and enemies that are down.</summary>
internal enum MeleeMove
{
	Neutral,
	Forward,
	Strafe,
	Back,
	Heavy,
	Slide,
	Air,
	/// <summary>Falls until it reaches the ground.</summary>
	Slam,
	HeavySlam
}

/// <summary>A part of an attack in which it can hit. Times are fractions of the clip.</summary>
/// <param name="Limb">0 is the right hand, 1 the left, 2 and 3 are the feet and 4 is the head.</param>
/// <param name="Damage">Multiplies the damage of the weapon.</param>
/// <param name="ComboHits">How much a hit adds to the combo counter.</param>
internal readonly record struct MeleeSweep( float Start, float End, int Limb, float Damage, int ComboHits );

/// <param name="Windup">The clip before the attack, for one that charges or falls. Otherwise null.</param>
/// <param name="Next">When the next attack of a combo can start, as a fraction of the clip.</param>
/// <param name="SlamTime">When the weapon hits the ground, or null when it does not.</param>
/// <param name="Events">What happens in the clip, for its sounds.</param>
/// <param name="WindupEvents">The same for the clip before it.</param>
internal sealed record MeleeAttack( string Clip, string Windup, float Damage, MeleeSweep[] Sweeps, float Next, float? SlamTime, TimedEvent[] Events, TimedEvent[] WindupEvents );

/// <summary>What a weapon does to everything around the place where it hits the ground.</summary>
/// <param name="Radius">In metres.</param>
/// <param name="Falloff">How much of the damage is gone at the edge.</param>
internal readonly record struct MeleeSlam( float Radius, float Falloff, float Damage );

/// <summary>
/// The attacks of a weapon. The game has a tree of them for each stance, which names a set of attacks for each situation. An attack
/// names its animation, and the animation has the moments at which it can hit.
/// </summary>
internal sealed class MeleeStance
{
	static readonly (MeleeMove Move, string List, string[] Keys)[] Sources =
	[
		(MeleeMove.Neutral, "EquippedAttackSets", ["CC_GROUND"]),
		(MeleeMove.Forward, "EquippedAttackSets", ["CC_GROUND_BRANCH_A", "CC_GROUND"]),
		(MeleeMove.Strafe, "EquippedAttackSets", ["CC_GROUND_BRANCH_B", "CC_GROUND"]),
		(MeleeMove.Back, "EquippedAttackSets", ["CC_GROUND_BRANCH_C", "CC_GROUND"]),
		(MeleeMove.Heavy, "EquippedAttackSets", ["CC_GROUND_HEAVY"]),
		(MeleeMove.Slide, "EquippedAttackSets", ["CC_SLIDING"]),
		(MeleeMove.Air, "EquippedAttackSets", ["CC_AIR"]),
		(MeleeMove.Slam, "AerialAttacks", ["BP_CROUCH", "BP_DOWN"])
	];

	readonly PackagesBin _packages;
	readonly CachePackage _headers;
	readonly Dictionary<MeleeMove, MeleeAttack[]> _attacks = [];

	public MeleeSlam Slam { get; }
	public MeleeSlam HeavySlam { get; }

	public MeleeStance( PackagesBin packages, CachePackage headers, string weapon )
	{
		_packages = packages;
		_headers = headers;
		var tree = Read( FindTree( weapon ) );
		foreach ( var (move, list, keys) in Sources )
		{
			foreach ( var key in keys )
			{
				if ( First( tree, list, key ) is not { } found ) continue;
				var attacks = move == MeleeMove.Slam ? [found] : AttacksOf( found );
				var read = attacks.Select( ReadAttack ).Where( x => x is not null ).ToArray();
				if ( read.Length == 0 ) continue;
				_attacks[move] = read;
				break;
			}
		}
		if ( _attacks.TryGetValue( MeleeMove.Slam, out var slams ) ) _attacks[MeleeMove.HeavySlam] = slams;
		if ( !_attacks.ContainsKey( MeleeMove.Neutral ) ) throw new InvalidDataException( $"{weapon} has no attacks" );
		Slam = ReadSlam( weapon, "MeleeSlam" );
		HeavySlam = ReadSlam( weapon, "HeavySlam" );
	}

	/// <summary>The attacks that follow each other, or none when the stance lacks them.</summary>
	public MeleeAttack[] this[MeleeMove move] => _attacks.GetValueOrDefault( move, [] );
	public IEnumerable<MeleeAttack> All => _attacks.Values.SelectMany( x => x ).Distinct();

	/// <summary>The stance that the game puts on the weapon when a player has none.</summary>
	string FindTree( string weapon )
	{
		foreach ( var path in _packages.Lineage( weapon ) )
		{
			var tree = Get( PropertyNode.Parse( _packages.ReadText( path ) ), "DefaultModOverrides", "Stance" )?.Value;
			if ( PropertyNode.IsSet( tree ) ) return PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), tree );
		}
		throw new InvalidDataException( $"{weapon} has no stance" );
	}

	List<(string Path, PropertyNode Properties)> Read( string path ) => _packages.Lineage( path ).Select( x => (x, PropertyNode.Parse( _packages.ReadText( x ) )) ).ToList();

	/// <summary>The value nearest to the asset itself, with names made absolute. An empty text removes what a parent has.</summary>
	static string First( List<(string Path, PropertyNode Properties)> lineage, params string[] keys )
	{
		foreach ( var (path, properties) in lineage )
		{
			if ( Get( properties, keys )?.Value is not { Length: > 0 } value ) continue;
			return PropertyNode.IsSet( value ) ? PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), value ) : null;
		}
		return null;
	}

	static PropertyNode Get( PropertyNode node, params string[] keys ) => keys.Aggregate( node, ( x, key ) => x?[key] );

	IEnumerable<string> AttacksOf( string set )
	{
		foreach ( var (path, properties) in Read( set ) )
			if ( properties["Attacks"] is { Children.Count: > 0 } list ) return list.Children.Where( x => PropertyNode.IsSet( x.Value ) ).Select( x => PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), x.Value ) );
		return [];
	}

	MeleeAttack ReadAttack( string path )
	{
		var lineage = Read( path );
		if ( FindClip( First( lineage, "Attack", "Animation" ) ) is not { } clip ) return null;

		float Number( string key ) => lineage.Select( x => Get( x.Properties, "AttackProperties", key )?.Number ).FirstOrDefault( x => x is not null ) ?? 1;
		var (damage, hits) = (Number( "BaseDamageAtten" ), (int)Number( "ComboHitsToAdd" ));
		var swings = lineage.Select( x => x.Properties["PerSwingOverrides"] ).FirstOrDefault( x => x is not null )?.Children ?? [];

		var sweeps = new List<MeleeSweep>();
		var open = new Dictionary<int, (float Start, int Swing)>();
		float next = 0;
		float? slam = null;
		var events = TimedEvent.Read( _packages, _headers, clip, IsSweep );
		foreach ( var (time, name, limb) in events )
		{
			if ( IsSweep( name ) ) open.TryAdd( limb, (time, sweeps.Count + open.Count) );
			else if ( name.StartsWith( "EndMeleeSweep", StringComparison.Ordinal ) && open.Remove( limb, out var begin ) )
			{
				var own = swings.ElementAtOrDefault( begin.Swing );
				var properties = own?["overrideAttackProperties"]?.Number == 1 ? own["attackProperties"] : null;
				sweeps.Add( new( begin.Start, time, limb, properties?["BaseDamageAtten"]?.Number ?? damage, (int)(properties?["ComboHitsToAdd"]?.Number ?? hits) ) );
			}
			else if ( name == "WaitStart" ) next = time;
			else if ( name is "MeleeSlam" or "HeavySlam" ) slam ??= time;
		}
		// Not all clips say when they hit, and these numbers are what the others have on average.
		if ( sweeps.Count == 0 ) sweeps.Add( new( 0.25f, 0.6f, 0, damage, hits ) );
		var windup = FindClip( First( lineage, "Extra", "Animation" ) );
		return new( clip, windup, damage, sweeps.ToArray(), Math.Clamp( Math.Max( next, sweeps.Max( x => x.End ) + 0.05f ), 0, 1 ), slam,
			events, windup is null ? [] : TimedEvent.Read( _packages, _headers, windup, _ => true ) );
	}

	static bool IsSweep( string name ) => name.StartsWith( "StartMeleeSweep", StringComparison.Ordinal );

	/// <summary>A clip can be a trimmed version of another, which mostly has a file of its own.</summary>
	string FindClip( string path )
		=> path is null ? null : _headers.Contains( path ) ? path : _packages.Contains( path ) ? _packages.Lineage( path ).FirstOrDefault( _headers.Contains ) : null;

	MeleeSlam ReadSlam( string weapon, string trigger )
	{
		foreach ( var (_, properties) in Read( weapon ) )
		{
			if ( properties["Slams"]?.Children.FirstOrDefault( x => x["TriggeringAnimEvent"]?.Value == trigger ) is not { } slam ) continue;
			return new( slam["Radius"]?.Number ?? 7, slam["FallOffMax"]?.Number ?? 0.5f, slam["BaseDamageAttenuation"]?.Number ?? 1 );
		}
		return new( 7, 0.5f, 1 );
	}
}
