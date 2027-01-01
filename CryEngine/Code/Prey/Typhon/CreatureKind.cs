using System;
using System.Collections.Generic;
using System.Linq;

namespace Prey;

/// <summary>How a kind of creature gets about.</summary>
internal enum Gait { Ground, Hover, Still }

/// <summary>
/// A kind of alien or robot: what it looks like, how it's built and what it can do. Sizes and speeds are in metres.
/// Health is a tenth of the game's, like damage.
/// </summary>
internal abstract record CreatureKind( string Id, string Title, Rig Rig, string Character, float Health )
{
	public Gait Gait { get; init; }

	/// <summary>The space it takes up.</summary>
	public float Radius { get; init; } = 0.35f;
	public float Height { get; init; } = 1.9f;
	public float Mass { get; init; } = 80;

	public float WalkSpeed { get; init; } = 1.3f;
	public float RunSpeed { get; init; } = 4;

	/// <summary>How quickly it turns.</summary>
	public float Turn { get; init; } = 8;

	/// <summary>How far above the ground something that hovers is, and how far its model is above where it stands.</summary>
	public float Hover { get; init; }
	public float Lift { get; init; }

	/// <summary>How much larger it is than the game has it.</summary>
	public float Scale { get; init; } = 1;

	/// <summary>It bursts, leaving no body.</summary>
	public bool Bursts { get; init; }

	public Move[] Moves { get; init; } = Array.Empty<Move>();

	/// <summary>Where the game keeps what it looks like.</summary>
	public string CharacterPath => $"{Rig.Characters}{Character}.cdf";

	/// <summary>What its model goes by. Kinds that look the same share one.</summary>
	public virtual string Look => Id;

	/// <summary>Parts that the game puts on it by code.</summary>
	public virtual IEnumerable<Fitting> Fittings => Array.Empty<Fitting>();

	/// <summary>Materials that aren't on it from the beginning, by the game's files.</summary>
	public virtual IEnumerable<string> LooseMaterials => Array.Empty<string>();
	public virtual IEnumerable<MaterialKey> LooseKeys => LooseMaterials.Select( x => new MaterialKey( x, 0 ) );

	/// <summary>Everything it can be seen doing.</summary>
	public virtual IEnumerable<Move> AllMoves => Moves.Concat( Rig.Stunned is null ? Array.Empty<Move>() : new[] { Rig.Stunned } ).Concat( Rig.Flinches ).Concat( Rig.Staggers ).Concat( Rig.Deaths ).Concat( Rig.Risings ).Concat( Rig.Fidgets ).Concat( Rig.Searches ).Concat( Rig.GivesUp is null ? Array.Empty<Move>() : new[] { Rig.GivesUp } ).Concat( Rig.Notice is null ? Array.Empty<Move>() : new[] { Rig.Notice } ).Concat( Rig.Glooed ).Concat( Rig.BreaksOut is null ? Array.Empty<Move>() : new[] { Rig.BreaksOut } ).Concat( Rig.Acts ).Concat( Rig.Flies );

	public Move Find( string name ) => name is null ? null : AllMoves.FirstOrDefault( x => x.Name == name );

	public static IEnumerable<CreatureKind> Everyone => TyphonKind.All.Concat<CreatureKind>( RobotKind.All );

	/// <summary>Every animation that a rig needs, by all who share it.</summary>
	public static string[] ClipsOf( Rig rig )
		=> (rig.IsPerson ? new PersonKind( "", "", rig, "" ).AllMoves : Everyone.Where( x => x.Rig == rig ).SelectMany( x => x.AllMoves )).SelectMany( x => x.Clips )
			.Concat( new[] { rig.Idle, rig.Walk, rig.Run, rig.Sprint }.Where( x => x is not null ) )
			.Concat( rig.AllWays ? new[] { rig.Walk, rig.Run, rig.Sprint }.SelectMany( x => new[] { Rig.Way( x, "Backward" ), Rig.Way( x, "Left" ), Rig.Way( x, "Right" ) } ) : Array.Empty<string>() )
			.Concat( rig.Stances.SelectMany( x => new[] { x.Idle, x.Walk, Rig.Way( x.Walk, "Backward" ), Rig.Way( x.Walk, "Left" ), Rig.Way( x.Walk, "Right" ), x.Run }
				.Concat( x.RunsAllWays ? new[] { Rig.Way( x.Run, "Backward" ), Rig.Way( x.Run, "Left" ), Rig.Way( x.Run, "Right" ) } : Array.Empty<string>() ) ).Where( x => x is not null ) )
			.Concat( rig.Uppers )
			.Concat( rig.Moods )
			.Concat( rig.Aims.Select( x => x.Clip ) )
			.Where( x => x is not null ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
}

/// <summary>A solid part to go where the game has a place for one, and what it's made of: a lens.</summary>
internal sealed record Fitting( string Place, string Mesh, string Material );
