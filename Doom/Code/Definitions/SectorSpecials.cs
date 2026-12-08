using System;

namespace Doom;

/// <summary>Vanilla sector specials (the low 5 bits of a Boom generalised special).</summary>
public enum SectorSpecial : ushort
{
	Normal = 0,

	/// <summary>Light flashes randomly.</summary>
	LightFlicker = 1,

	/// <summary>Light strobes, 0.5 seconds dark.</summary>
	LightStrobeFast = 2,

	/// <summary>Light strobes, 1 second dark.</summary>
	LightStrobeSlow = 3,

	/// <summary>20% damage per second plus fast strobe.</summary>
	Damage20Strobe = 4,

	/// <summary>10% damage per second.</summary>
	Damage10 = 5,

	/// <summary>5% damage per second.</summary>
	Damage5 = 7,

	/// <summary>Light glows up and down.</summary>
	LightGlow = 8,

	/// <summary>Counts toward the secrets total when entered.</summary>
	Secret = 9,

	/// <summary>The ceiling closes 30 seconds after the level starts.</summary>
	DoorCloseIn30 = 10,

	/// <summary>20% damage per second; ends the level when health drops to 10% or less.</summary>
	ExitDamage20 = 11,

	/// <summary>Light strobes in sync with other sectors, 1 second dark.</summary>
	LightStrobeSlowSync = 12,

	/// <summary>Light strobes in sync with other sectors, 0.5 seconds dark.</summary>
	LightStrobeFastSync = 13,

	/// <summary>The door opens 5 minutes after the level starts.</summary>
	DoorRaiseIn5Minutes = 14,

	/// <summary>20% damage per second.</summary>
	Damage20 = 16,

	/// <summary>Light flickers like fire.</summary>
	LightFireFlicker = 17,
}

public static class SectorSpecials
{
	/// <summary>The vanilla part of a special. Boom generalised specials keep it in the low 5 bits.</summary>
	public static SectorSpecial Type( int special ) => (SectorSpecial)(special & 0x1F);

	/// <summary>Damage dealt every 32 tics to a player standing on the floor.</summary>
	public static int Damage( int special )
	{
		// Boom generalised: bits 5 and 6 hold 0, 5, 10 or 20.
		if ( special >= 32 )
		{
			return ((special >> 5) & 3) switch { 1 => 5, 2 => 10, 3 => 20, _ => 0 };
		}

		return Type( special ) switch
		{
			SectorSpecial.Damage5 => 5,
			SectorSpecial.Damage10 => 10,
			SectorSpecial.Damage20 or SectorSpecial.Damage20Strobe or SectorSpecial.ExitDamage20 => 20,
			_ => 0
		};
	}

	public static bool IsSecret( int special ) => special >= 32 ? (special & 0x80) != 0 : Type( special ) == SectorSpecial.Secret;
}

/// <summary>A sector's floor and ceiling height, in map units.</summary>
public readonly record struct SectorHeights( float Floor, float Ceiling );

/// <summary>
/// Where vanilla's movers send a floor or ceiling, worked out from the sector and its neighbours. Shared by the map loader, which needs to know how far
/// planes can travel, and by <see cref="MovableSector"/>, which moves them.
/// </summary>
public static class SectorMoves
{
	public const float DoorGap = 4f;
	public const float CrushGap = 8f;

	internal readonly record struct Plane( int Line )
	{
		internal bool Ceiling => Line < 0x6000;
		internal int Direction => (Line & 64) == 0 ? -1 : 1;
		internal int Speed => 1 << ((Line >> 3) & 3);

		internal float Destination( SectorHeights self, IReadOnlyList<SectorHeights> neighbours, float textureHeight )
		{
			float height = Ceiling ? self.Ceiling : self.Floor;
			int target = (Line >> 7) & 7;
			if ( target == 4 ) return Ceiling ? self.Floor : self.Ceiling;
			if ( target == 5 ) return Math.Clamp( height + Direction * (textureHeight > 0 ? textureHeight : 32000), -32000, 32000 );
			if ( target >= 6 ) return height + Direction * (target == 6 ? 24 : 32);
			float? best = target == 1 && !Ceiling ? height : null;
			bool useCeiling = target == 3 ? !Ceiling : Ceiling;
			bool lowest = target == 1 || (target == 2 && Direction > 0) || (target == 3 && !Ceiling);
			foreach ( var n in neighbours )
			{
				float value = useCeiling ? n.Ceiling : n.Floor;
				if ( target == 2 && (value - height) * Direction <= 0 ) continue;
				if ( best is null || (lowest ? value < best : value > best) ) best = value;
			}
			return best ?? height;
		}
	}

	internal readonly record struct Stairs( int Line )
	{
		internal int Step => (((Line >> 6) & 3) switch { 0 => 4, 1 => 8, 2 => 16, _ => 24 }) * ((Line & 256) == 0 ? -1 : 1);
		internal float Speed => ((Line >> 3) & 3) switch { 0 => 0.25f, 1 => 0.5f, 2 => 2, _ => 4 };
		internal bool IgnoreTexture => (Line & 512) != 0;
	}

	internal enum LiftTarget { LowestFloor, NextLowerFloor, LowestCeiling, Perpetual }

	internal readonly record struct Lift( LiftTarget Target, float Speed, float Wait )
	{
		internal static Lift FromLine( int line ) => new( (LiftTarget)((line >> 8) & 3), 2 << ((line >> 3) & 3),
			((line >> 6) & 3) switch { 0 => 1, 1 => 3, 2 => 5, _ => 10 } );

		internal (float Low, float High) Range( SectorHeights self, IReadOnlyList<SectorHeights> neighbours )
		{
			float low = self.Floor, high = self.Floor;
			if ( Target == LiftTarget.NextLowerFloor ) return (NextLowerFloor( self.Floor, neighbours ), high);
			foreach ( var n in neighbours )
			{
				low = MathF.Min( low, Target == LiftTarget.LowestCeiling ? n.Ceiling : n.Floor );
				if ( Target == LiftTarget.Perpetual ) high = MathF.Max( high, n.Floor );
			}
			return (low, high);
		}
	}

	internal readonly record struct FloorMove( float Target, float Speed = 1 );

	internal static FloorMove? FloorDestination( SectorAction action, SectorHeights self, IReadOnlyList<SectorHeights> neighbours, float textureHeight )
	{
		switch ( action )
		{
			case SectorAction.FloorLowerToHighest: return new( HighestFloor( neighbours ) );
			case SectorAction.FloorTurboLower:
				float highest = HighestFloor( neighbours );
				return new( highest == self.Floor ? highest : highest + 8, 4 );
			case SectorAction.FloorLowerToLowest or SectorAction.FloorLowerAndChange: return new( LowestFloor( self, neighbours ) );
			case SectorAction.FloorRaiseToLowestCeiling or SectorAction.FloorRaiseCrush: return new( RaiseFloorTarget( self, neighbours, action == SectorAction.FloorRaiseCrush ) );
			case SectorAction.FloorRaiseToNearest: return new( NextHigherFloor( self.Floor, neighbours ) );
			case SectorAction.FloorRaiseTurbo: return new( NextHigherFloor( self.Floor, neighbours ), 4 );
			case SectorAction.FloorLowerToNearest: return new( NextLowerFloor( self.Floor, neighbours ) );
			case SectorAction.FloorRaise24 or SectorAction.FloorRaise24AndChange: return new( self.Floor + 24 );
			case SectorAction.FloorRaise512: return new( self.Floor + 512 );
			case SectorAction.FloorRaiseToTexture: return new( self.Floor + textureHeight );
			default: return null;
		}
	}

	/// <summary>Includes the sector's own floor.</summary>
	public static float LowestFloor( SectorHeights self, IEnumerable<SectorHeights> neighbours )
		=> neighbours.Aggregate( self.Floor, ( min, n ) => MathF.Min( min, n.Floor ) );

	/// <summary>Neighbours only, -500 if there are none.</summary>
	public static float HighestFloor( IEnumerable<SectorHeights> neighbours )
		=> neighbours.Aggregate( -500f, ( max, n ) => MathF.Max( max, n.Floor ) );

	/// <summary>The lowest neighbouring floor above <paramref name="height"/>, else the height itself.</summary>
	public static float NextHigherFloor( float height, IEnumerable<SectorHeights> neighbours )
	{
		float next = float.MaxValue;
		foreach ( var n in neighbours )
			if ( n.Floor > height ) next = MathF.Min( next, n.Floor );
		return next == float.MaxValue ? height : next;
	}

	internal static float NextLowerFloor( float height, IEnumerable<SectorHeights> neighbours )
	{
		float next = float.MinValue;
		foreach ( var n in neighbours )
			if ( n.Floor < height ) next = MathF.Max( next, n.Floor );
		return next == float.MinValue ? height : next;
	}

	/// <summary>Neighbours only, int.MaxValue if there are none.</summary>
	public static float LowestCeiling( IEnumerable<SectorHeights> neighbours )
		=> neighbours.Aggregate( float.MaxValue, ( min, n ) => MathF.Min( min, n.Ceiling ) );

	/// <summary>Neighbours only, 0 if there are none.</summary>
	public static float HighestCeiling( IEnumerable<SectorHeights> neighbours )
		=> neighbours.Aggregate( 0f, ( max, n ) => MathF.Max( max, n.Ceiling ) );

	/// <summary>Where a door's ceiling opens to: 4 below the lowest neighbouring ceiling.</summary>
	public static float DoorTop( SectorHeights self, IEnumerable<SectorHeights> neighbours )
	{
		float lowest = LowestCeiling( neighbours );
		return lowest == float.MaxValue ? self.Ceiling : lowest - DoorGap;
	}

	/// <summary>
	/// Every height an action can send this sector's planes to, given its current state. The map
	/// loader uses it to size the wall pieces that travel with a moving plane.
	/// </summary>
	public static IEnumerable<(bool Ceiling, float Height)> Reach( SectorAction action, int amount, SectorHeights self,
		IReadOnlyList<SectorHeights> neighbours, float shortestLowerTexture, float shortestUpperTexture = 0 )
	{
		if ( FloorDestination( action, self, neighbours, shortestLowerTexture ) is { } floor )
		{
			yield return (false, floor.Target);
			yield break;
		}
		switch ( action )
		{
			case SectorAction.GeneralizedDoor or SectorAction.DoorRaise or SectorAction.DoorOpen or SectorAction.DoorClose or SectorAction.DoorCloseWaitOpen
				or SectorAction.DoorBlazeRaise or SectorAction.DoorBlazeOpen or SectorAction.DoorBlazeClose:
				yield return (true, self.Floor);
				yield return (true, DoorTop( self, neighbours ));
				break;

			case SectorAction.PlatRaiseToNearestAndChange:
				yield return (false, NextHigherFloor( self.Floor, neighbours ));
				break;

			case SectorAction.ElevatorUp or SectorAction.ElevatorDown:
				foreach ( var n in neighbours )
				{
					if ( action == SectorAction.ElevatorUp ? n.Floor <= self.Floor : n.Floor >= self.Floor ) continue;
					yield return (false, n.Floor);
					yield return (true, self.Ceiling + n.Floor - self.Floor);
				}
				break;
			case SectorAction.ElevatorToFloor:
				yield return (false, amount);
				yield return (true, self.Ceiling + amount - self.Floor);
				break;

			case SectorAction.PlatRaiseAndChange:
				yield return (false, self.Floor + amount);
				break;

			case SectorAction.GeneralizedPlane:
				var plane = new Plane( amount );
				yield return (plane.Ceiling, plane.Destination( self, neighbours, plane.Ceiling ? shortestUpperTexture : shortestLowerTexture ));
				break;

			case SectorAction.GeneralizedLift:
				var range = Lift.FromLine( amount ).Range( self, neighbours );
				yield return (false, range.Low);
				yield return (false, range.High);
				break;

			case SectorAction.PlatDownWaitUpStay or SectorAction.PlatBlazeDownWaitUpStay:
				yield return (false, MathF.Min( LowestFloor( self, neighbours ), self.Floor ));
				break;

			case SectorAction.PlatPerpetualRaise:
				yield return (false, MathF.Min( LowestFloor( self, neighbours ), self.Floor ));
				yield return (false, MathF.Max( HighestFloor( neighbours ), self.Floor ));
				break;

			case SectorAction.CeilingLowerToFloor:
				yield return (true, self.Floor);
				break;

			case SectorAction.CeilingLowerAndCrush or SectorAction.CeilingCrushAndRaise
				or SectorAction.CeilingFastCrushAndRaise or SectorAction.CeilingSilentCrushAndRaise or SectorAction.GeneralizedCrusher:
				yield return (true, self.Floor + CrushGap);
				break;

			case SectorAction.CeilingRaiseToHighest:
				yield return (true, HighestCeiling( neighbours ));
				break;
		}
	}

	/// <summary>RaiseFloor / raiseFloorCrush: the lowest neighbouring ceiling, no higher than its own, 8 lower if crushing.</summary>
	public static float RaiseFloorTarget( SectorHeights self, IEnumerable<SectorHeights> neighbours, bool crush )
	{
		float target = MathF.Min( LowestCeiling( neighbours ), self.Ceiling );
		return crush ? target - CrushGap : target;
	}
}
