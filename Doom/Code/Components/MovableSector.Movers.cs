using System;

namespace Doom;

/// <summary>
/// Moves sector doors, floors, ceilings and lifts.
/// Speeds are map units per tic.
/// </summary>
partial class MovableSector
{
	public const float TicRate = 35f;

	const float FloorSpeed = 1f;
	const float CeilingSpeed = 1f;
	const float VDoorSpeed = 2f;
	const float PlatSpeed = 1f;

	/// <summary>Time a raised door stays open, in tics.</summary>
	const float DoorWait = 150 / TicRate;

	/// <summary>PLATWAIT, 3 seconds.</summary>
	const float PlatWait = 3f;

	/// <summary>Floors and ceilings play the stone grinding sound every 8 tics while moving.</summary>
	const float StoneInterval = 8 / TicRate;

	private Mover _mover;

	/// <summary>
	/// Starts a tagged special on this sector.
	/// Returns false if the sector is already busy or the action isn't a mover.
	/// </summary>
	public bool Start( SectorAction action, int amount = 0, MovableSector front = null, string frontMaterial = null, int frontSpecial = 0 )
	{
		switch ( action )
		{
			case SectorAction.GeneralizedCrusher when ResumeCrusher(): return true;
			case SectorAction.CeilingCrushStop: return SetPaused<CeilingMover>( true );
			case SectorAction.PlatStop: return SetPaused<PlatMover>( true );
			case SectorAction.GeneralizedLift when SectorMoves.Lift.FromLine( amount ).Target == SectorMoves.LiftTarget.Perpetual && ResumePlat(): return true;
			case SectorAction.Stairs8: return BuildStairs( 8, FloorSpeed / 4 );
			case SectorAction.Stairs16Turbo: return BuildStairs( 16, FloorSpeed * 4 );
			case SectorAction.Donut: return StartDonut();
		}

		if ( IsBusy ) return false;

		_mover = action == SectorAction.ElevatorToFloor
			? new FloorMover( this, front.IsValid() ? front.FloorHeight : amount, 4, clearance: CeilingHeight - FloorHeight )
			: CreateMover( action, amount );
		if ( _mover is null || !LineSpecials.ChangesFlat( action, amount ) ) return _mover is not null;
		if ( action == SectorAction.PlatRaiseToNearestAndChange ) SetSpecial( 0 );
		if ( action == SectorAction.FloorRaise24AndChange ) SetSpecial( front.IsValid() ? front.Special : frontSpecial );
		var plane = new SectorMoves.Plane( amount );
		bool ceiling = action == SectorAction.GeneralizedPlane && plane.Ceiling;
		if ( Surface( ceiling ) is not { } surface ) return true;
		var path = front.IsValid() ? front.Surface( ceiling )?.CurrentPath ?? frontMaterial : frontMaterial;
		if ( action is SectorAction.PlatRaiseAndChange or SectorAction.PlatRaiseToNearestAndChange or SectorAction.FloorRaise24AndChange )
		{
			if ( path is not null ) surface.Replacement = path;
			return true;
		}
		bool lower = action == SectorAction.FloorLowerAndChange;
		int sourceSpecial = front.IsValid() ? front.Special : frontSpecial;
		if ( lower || (amount & 32) != 0 )
		{
			var target = lower ? SectorMoves.LowestFloor( Heights, NeighbourHeights ) :
				plane.Destination( Heights, NeighbourHeights.ToArray(), ceiling ? ShortestUpperTexture : ShortestLowerTexture );
			var model = surface.ModelAt( target, ceiling, !lower && ((amount >> 7) & 7) is 3 or 4 );
			if ( model is null ) return true;
			path = model.Sector.IsValid() ? model.Sector.Surface( ceiling )?.CurrentPath ?? model.Material : model.Material;
			sourceSpecial = model.Sector.IsValid() ? model.Sector.Special : model.Special;
		}
		pendingMaterial = path;
		pendingSurface = surface;
		if ( lower || (amount & 0xc00) == 0xc00 ) pendingSpecial = sourceSpecial;
		else if ( (amount & 0xc00) == 0x400 ) pendingSpecial = 0;
		return true;
	}

	/// <summary>
	/// a door used directly. Using a raising door while it's open or opening closes
	/// it again, and using it while it closes reopens it. Only players close doors this way.
	/// </summary>
	public bool UseDoor( SectorAction action, bool repeatable, GameObject user )
	{
		if ( _mover is DoorMover door )
		{
			if ( !repeatable ) return false;

			if ( door.Direction == -1 )
				door.Direction = 1;
			else if ( user.IsValid() && user.GetComponentInParent<PlayerController>().IsValid() )
				door.Direction = -1;

			return true;
		}

		if ( IsBusy ) return false;

		_mover = CreateMover( action, 0 );
		return _mover is not null;
	}

	private Mover CreateMover( SectorAction action, int amount )
	{
		var self = Heights;
		var neighbours = NeighbourHeights.ToArray();

		if ( SectorMoves.FloorDestination( action, self, neighbours, ShortestLowerTexture ) is { } floor )
		{
			if ( action == SectorAction.FloorRaiseToTexture && !(ShortestLowerTexture > 0) ) return null;
			return new FloorMover( this, floor.Target, floor.Speed, floor.Direction ) { Crush = action == SectorAction.FloorRaiseCrush };
		}

		switch ( action )
		{
			case SectorAction.GeneralizedDoor or SectorAction.DoorRaise or SectorAction.DoorOpen or SectorAction.DoorClose
				or SectorAction.DoorCloseWaitOpen or SectorAction.DoorBlazeRaise or SectorAction.DoorBlazeOpen or SectorAction.DoorBlazeClose:
			{
				var kind = action switch
				{
					SectorAction.GeneralizedDoor => (DoorMover.Kind)((amount >> 5) & 3),
					SectorAction.DoorOpen or SectorAction.DoorBlazeOpen => DoorMover.Kind.Open,
					SectorAction.DoorClose or SectorAction.DoorBlazeClose => DoorMover.Kind.Close,
					SectorAction.DoorCloseWaitOpen => DoorMover.Kind.CloseWaitOpen,
					_ => DoorMover.Kind.Raise
				};
				bool blaze = action is SectorAction.DoorBlazeRaise or SectorAction.DoorBlazeOpen or SectorAction.DoorBlazeClose;
				float speed = action == SectorAction.GeneralizedDoor ? VDoorSpeed * (1 << ((amount >> 3) & 3)) : VDoorSpeed * (blaze ? 4 : 1);
				float wait = action == SectorAction.GeneralizedDoor
					? (((amount >> 8) & 3) switch { 0 => 35, 1 => 150, 2 => 300, _ => 1050 }) / TicRate
					: kind == DoorMover.Kind.CloseWaitOpen ? 30f : DoorWait;
				var door = new DoorMover( this, kind, speed, wait )
				{
					Top = kind == DoorMover.Kind.CloseWaitOpen ? self.Ceiling : SectorMoves.DoorTop( self, neighbours ),
					Direction = kind is DoorMover.Kind.Close or DoorMover.Kind.CloseWaitOpen ? -1 : 1,
					BlazeCloseAtBottom = blaze
				};
				if ( door.Direction < 0 || door.Top != self.Ceiling ) door.PlayMovement();
				return door;
			}

			case SectorAction.GeneralizedPlane:
			{
				var plane = new SectorMoves.Plane( amount );
				float target = plane.Destination( self, neighbours, plane.Ceiling ? ShortestUpperTexture : ShortestLowerTexture );
				return plane.Ceiling ? new CeilingMover( this, plane.Speed ) { Top = target, Bottom = target, Direction = plane.Direction }
					: new FloorMover( this, target, plane.Speed, plane.Direction ) { LimitToCeiling = plane.Direction > 0 };
			}

			case SectorAction.ElevatorUp or SectorAction.ElevatorDown:
				float stop = action == SectorAction.ElevatorUp ? SectorMoves.NextHigherFloor( self.Floor, neighbours ) : SectorMoves.NextLowerFloor( self.Floor, neighbours );
				return new FloorMover( this, stop, 4, clearance: self.Ceiling - self.Floor );

			case SectorAction.CeilingLowerToFloor:
				return new CeilingMover( this, CeilingSpeed ) { Bottom = self.Floor, Direction = -1 };

			case SectorAction.CeilingLowerAndCrush:
				return new CeilingMover( this, CeilingSpeed ) { SlowOnContact = true, Bottom = self.Floor + SectorMoves.CrushGap, Direction = -1 };

			case SectorAction.CeilingRaiseToHighest:
				return new CeilingMover( this, CeilingSpeed ) { Top = SectorMoves.HighestCeiling( neighbours ), Direction = 1 };

			case SectorAction.CeilingCrushAndRaise or SectorAction.CeilingFastCrushAndRaise or SectorAction.CeilingSilentCrushAndRaise or SectorAction.GeneralizedCrusher:
			{
				bool general = action == SectorAction.GeneralizedCrusher;
				float speed = general ? CeilingSpeed * (1 << ((amount >> 3) & 3)) : action == SectorAction.CeilingFastCrushAndRaise ? CeilingSpeed * 2 : CeilingSpeed;
				bool silent = action == SectorAction.CeilingSilentCrushAndRaise;
				return new CeilingMover( this, speed )
				{
					Cycles = true, Top = self.Ceiling, Bottom = self.Floor + SectorMoves.CrushGap, Direction = -1,
					Quiet = silent || (general && (amount & 64) != 0),
					PlayStop = silent,
					SlowOnContact = general ? speed <= CeilingSpeed * 2 : action != SectorAction.CeilingFastCrushAndRaise
				};
			}

			case SectorAction.GeneralizedLift or SectorAction.PlatDownWaitUpStay or SectorAction.PlatBlazeDownWaitUpStay or SectorAction.PlatPerpetualRaise:
			{
				var lift = action == SectorAction.GeneralizedLift ? SectorMoves.Lift.FromLine( amount )
					: new SectorMoves.Lift( action == SectorAction.PlatPerpetualRaise ? SectorMoves.LiftTarget.Perpetual : SectorMoves.LiftTarget.LowestFloor, action == SectorAction.PlatBlazeDownWaitUpStay ? 8 : 4, PlatWait );
				var (low, high) = lift.Range( self, neighbours );
				bool perpetual = lift.Target == SectorMoves.LiftTarget.Perpetual;
				Play( PlatStartSound, false );
				return new PlatMover( this, perpetual ? PlatMover.Kind.PerpetualRaise : PlatMover.Kind.DownWaitUpStay, lift.Speed )
				{
					Low = low, High = high, Wait = lift.Wait,
					MovingUp = perpetual && Random.Shared.Next( 2 ) == 0,
				};
			}

			case SectorAction.PlatRaiseAndChange or SectorAction.PlatRaiseToNearestAndChange:
				Play( StoneMoveSound, false );
				return new PlatMover( this, PlatMover.Kind.RaiseAndChange, PlatSpeed / 2 )
				{
					Low = self.Floor,
					High = action == SectorAction.PlatRaiseAndChange ? self.Floor + amount : SectorMoves.NextHigherFloor( self.Floor, neighbours ),
					MovingUp = true,
				};
		}

		return null;
	}

	internal void MoveStep( float height, float speed ) => _mover = new FloorMover( this, height, speed );

	private bool BuildStairs( float stepSize, float speed )
	{
		if ( IsBusy ) return false;

		float height = FloorHeight;
		for ( var step = this; step.IsValid() && !step.IsBusy; step = step.StairNext )
		{
			height += stepSize;
			step.MoveStep( height, speed );
		}

		return true;
	}

	/// <summary>The pillar sinks and the ring around it rises, both to the floor beyond the ring.</summary>
	private bool StartDonut()
	{
		if ( IsBusy || !DonutRing.IsValid() || DonutRing.IsBusy || DonutModel is null ) return false;

		var outer = DonutModel.Sector;
		float height = outer.IsValid() ? outer.FloorHeight : DonutModel.Floor;
		DonutRing.pendingSurface = DonutRing.Surface( false );
		DonutRing.pendingMaterial = outer.IsValid() ? outer.Surface( false )?.CurrentPath ?? DonutModel.Material : DonutModel.Material;
		DonutRing.pendingSpecial = 0;
		DonutRing._mover = new FloorMover( DonutRing, height, FloorSpeed / 2, 1 );
		_mover = new FloorMover( this, height, FloorSpeed / 2, -1 );
		return true;
	}

	public bool ResumeCrusher() => SetPaused<CeilingMover>( false );
	public bool ResumePlat() => SetPaused<PlatMover>( false );

	private bool SetPaused<T>( bool paused ) where T : Mover
	{
		if ( _mover is not T mover || mover.Paused == paused ) return false;
		mover.Paused = paused;
		return true;
	}

	private abstract class Mover( MovableSector sector, float speed )
	{
		protected readonly MovableSector Sector = sector;
		public float Speed = speed;
		public bool Paused;
		private float _stoneTimer;

		/// <summary>Advances the mover. False once it has finished and should be removed.</summary>
		public abstract bool Tick( float delta );

		private long lastDamageInterval = -1;

		protected bool DamageDue()
		{
			long interval = (long)(Time.Now * TicRate / 4);
			if ( interval == lastDamageInterval ) return false;
			lastDamageInterval = interval;
			return true;
		}

		protected void GrindSound( float delta, bool ceiling )
		{
			_stoneTimer -= delta;
			if ( _stoneTimer > 0 ) return;

			_stoneTimer += StoneInterval;
			Sector.Play( Sector.StoneMoveSound, ceiling );
		}
	}

	/// <summary>Direction: 1 opening, -1 closing, 0 waiting open, 2 waiting closed.</summary>
	private sealed class DoorMover( MovableSector sector, DoorMover.Kind kind, float speed, float wait = DoorWait ) : Mover( sector, speed )
	{
		public enum Kind { Raise, Open, CloseWaitOpen, Close, RaiseIn5Minutes }

		public int Direction;
		public float Top, Countdown;
		public bool BlazeCloseAtBottom;

		public void PlayMovement()
		{
			bool fast = Speed >= VDoorSpeed * 4;
			Sector.Play( Direction > 0 ? (fast ? Sector.BlazeOpenSound : Sector.DoorOpenSound)
				: (fast ? Sector.BlazeCloseSound : Sector.DoorCloseSound), true );
		}

		public override bool Tick( float delta )
		{
			if ( Direction is 0 or 2 )
			{
				Countdown -= delta;
				if ( Countdown > 0 ) return true;
				Direction = kind is Kind.RaiseIn5Minutes or Kind.CloseWaitOpen ? 1 : -1;
				if ( kind == Kind.RaiseIn5Minutes ) kind = Kind.Raise;
				PlayMovement();
				return true;
			}
			bool closing = Direction < 0;
			if ( closing && Sector.CeilingBlocked( Sector.FloorHeight, Speed, delta ) )
			{
				if ( kind != Kind.Close )
				{
					Direction = 1;
					PlayMovement();
				}
				return true;
			}
			if ( !Sector.MovePlane( true, closing ? Sector.FloorHeight : Top, Speed, delta ) ) return true;
			if ( closing && BlazeCloseAtBottom ) PlayMovement();
			if ( closing ? kind != Kind.CloseWaitOpen : kind != Kind.Raise ) return false;
			Direction = 0;
			Countdown = wait;
			return true;
		}
	}

	private sealed class FloorMover( MovableSector sector, float destination, float speed, int direction = 0, float? clearance = null ) : Mover( sector, speed )
	{
		public bool LimitToCeiling { get; init; }
		public bool Crush { get; init; }

		public override bool Tick( float delta )
		{
			GrindSound( delta, false );

			if ( clearance is float gap && Sector.CeilingBlocked( destination + gap, Speed, delta ) ) return true;
			float target = LimitToCeiling ? MathF.Min( destination, Sector.CeilingHeight ) : destination;
			if ( Crush && DamageDue() )
				Sector.TouchesCeiling( MathF.Min( target - Sector.FloorHeight, Speed * TicRate * delta ), damage: true, risingFloor: true );
			bool arrived = Sector.MovePlane( false, target, Speed, delta, direction );
			if ( clearance.HasValue ) Sector.CeilingHeight = Sector.FloorHeight + clearance.Value;
			if ( !arrived ) return true;

			Sector.Play( Sector.PlatStopSound, false );
			return false;
		}
	}

	/// <summary>Direction: 1 up, -1 down, 0 stopped (in stasis).</summary>
	private sealed class CeilingMover( MovableSector sector, float speed ) : Mover( sector, speed )
	{
		public float Top, Bottom;
		public int Direction;
		public bool Cycles, Quiet, PlayStop, SlowOnContact;
		private readonly float normalSpeed = speed;

		public override bool Tick( float delta )
		{
			if ( !Quiet ) GrindSound( delta, true );

			bool descending = Direction < 0;
			if ( descending )
			{
				bool blocked = Sector.CeilingBlocked( Bottom, Speed, delta, Cycles && DamageDue() );
				if ( blocked )
				{
					if ( SlowOnContact ) Speed = CeilingSpeed / 8;
					if ( !Cycles ) return true;
				}
			}

			if ( !Sector.MovePlane( true, descending ? Bottom : Top, Speed, delta, Direction ) ) return true;
			if ( !Cycles ) return false;
			if ( PlayStop ) Sector.Play( Sector.PlatStopSound, true );
			Direction = -Direction;
			Speed = normalSpeed;
			return true;
		}
	}

	private sealed class PlatMover( MovableSector sector, PlatMover.Kind kind, float speed ) : Mover( sector, speed )
	{
		public enum Kind { PerpetualRaise, DownWaitUpStay, RaiseAndChange }

		public float Low;
		public float High;
		public float Wait;
		public bool MovingUp;
		private float _count;

		public override bool Tick( float delta )
		{
			if ( _count > 0 )
			{
				_count -= delta;
				if ( _count <= 0 )
					Sector.Play( Sector.PlatStartSound, false );
				return true;
			}

			if ( MovingUp && kind == Kind.RaiseAndChange ) GrindSound( delta, false );
			if ( !Sector.MovePlane( false, MovingUp ? High : Low, Speed, delta ) ) return true;
			Sector.Play( Sector.PlatStopSound, false );
			if ( MovingUp && kind != Kind.PerpetualRaise ) return false;
			MovingUp = !MovingUp;
			_count = Wait;
			return true;
		}
	}
}
