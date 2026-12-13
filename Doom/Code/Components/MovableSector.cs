using System;

namespace Doom;

/// <summary>
/// A sector whose floor or ceiling can move.
/// </summary>
[Title( "Sector" )]
[Category( "Doom" )]
[Icon( "layers" )]
public sealed partial class MovableSector : Component
{
	/// <summary>The object tag for movable sectors with this sector tag. Line specials find their sectors by it.</summary>
	public static string TagFor( int sectorTag ) => $"sector.{sectorTag}";

	/// <summary>World units per map unit.</summary>
	[Property, ReadOnly] public float Scale { get; set; } = 1f;

	[Property, ReadOnly] public int Index { get; set; }
	[Property, ReadOnly] public int Tag { get; set; }
	[Property, ReadOnly] public int Special { get; set; }

	/// <summary>Carries the floor and every wall piece that rides on it.</summary>
	[Property, ReadOnly, Group( "Planes" )] public GameObject Floor { get; set; }

	/// <summary>Carries the ceiling and every wall piece that rides on it.</summary>
	[Property, ReadOnly, Group( "Planes" )] public GameObject Ceiling { get; set; }

	/// <summary>The local position of the floor at its authored height.</summary>
	[Property, ReadOnly, Group( "Planes" )] public Vector3 FloorOrigin { get; set; }

	/// <summary>The local position of the ceiling at its authored height.</summary>
	[Property, ReadOnly, Group( "Planes" )] public Vector3 CeilingOrigin { get; set; }

	[Property, ReadOnly, Group( "Planes" )] public float RestFloor { get; set; }
	[Property, ReadOnly, Group( "Planes" )] public float RestCeiling { get; set; }

	/// <summary>Neighbouring sectors that can move, so their live heights count.</summary>
	[Property, ReadOnly, Group( "Neighbours" )] public List<MovableSector> Neighbours { get; set; } = [];

	/// <summary>Floor (x) and ceiling (y) of neighbouring sectors that never move.</summary>
	[Property, ReadOnly, Group( "Neighbours" )] public List<Vector2> StaticNeighbours { get; set; } = [];

	/// <summary>Height of the shortest lower texture on the sector's lines, for raise-to-texture.</summary>
	[Property, ReadOnly, Group( "Specials" )] public float ShortestLowerTexture { get; set; }
	[Property, ReadOnly, Group( "Specials" )] public float ShortestUpperTexture { get; set; }

	/// <summary>The next step when this sector is part of a staircase.</summary>
	[Property, ReadOnly, Group( "Specials" )] public MovableSector StairNext { get; set; }

	/// <summary>The ring around this sector when it is the pillar of a donut.</summary>
	[Property, ReadOnly, Group( "Specials" )] public MovableSector DonutRing { get; set; }

	/// <summary>The outer floor that sets the final height and ring material.</summary>
	[Property, ReadOnly, Group( "Specials" )] public PlaneMaterial.Source DonutModel { get; set; }

	[Property, Hide] public SoundEvent DoorOpenSound { get; set; }
	[Property, Hide] public SoundEvent DoorCloseSound { get; set; }
	[Property, Hide] public SoundEvent BlazeOpenSound { get; set; }
	[Property, Hide] public SoundEvent BlazeCloseSound { get; set; }
	[Property, Hide] public SoundEvent PlatStartSound { get; set; }
	[Property, Hide] public SoundEvent PlatStopSound { get; set; }
	[Property, Hide] public SoundEvent StoneMoveSound { get; set; }

	public float FloorHeight
	{
		get => PlaneHeight( Floor, FloorOrigin, RestFloor );
		set => SetPlaneHeight( Floor, FloorOrigin, RestFloor, value );
	}

	public float CeilingHeight
	{
		get => PlaneHeight( Ceiling, CeilingOrigin, RestCeiling );
		set => SetPlaneHeight( Ceiling, CeilingOrigin, RestCeiling, value );
	}

	public SectorHeights Heights => new( FloorHeight, CeilingHeight );

	public IEnumerable<SectorHeights> NeighbourHeights =>
		Neighbours.Where( n => n.IsValid() ).Select( n => n.Heights )
			.Concat( StaticNeighbours.Select( n => new SectorHeights( n.x, n.y ) ) );

	/// <summary>True while a door, lift, floor or ceiling mover is running here.</summary>
	public bool IsBusy => _mover is not null;

	private float PlaneHeight( GameObject plane, Vector3 origin, float rest )
		=> plane.IsValid() ? rest + (plane.LocalPosition.z - origin.z) / Scale : rest;

	private void SetPlaneHeight( GameObject plane, Vector3 origin, float rest, float height )
	{
		if ( plane.IsValid() )
			plane.LocalPosition = origin.WithZ( origin.z + (height - rest) * Scale );
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		// Timed doors from sector specials.
		switch ( SectorSpecials.Type( Special ) )
		{
			case SectorSpecial.DoorCloseIn30:
				_mover = new DoorMover( this, DoorMover.Kind.Raise, VDoorSpeed ) { Direction = 0, Countdown = 30f, Top = CeilingHeight };
				break;

			case SectorSpecial.DoorRaiseIn5Minutes:
				_mover = new DoorMover( this, DoorMover.Kind.RaiseIn5Minutes, VDoorSpeed )
				{
					Direction = 2,
					Countdown = 5 * 60f,
					Top = SectorMoves.DoorTop( Heights, NeighbourHeights ),
				};
				break;
		}
	}

	private PlaneMaterial pendingSurface;
	private string pendingMaterial;
	private int? pendingSpecial;
	[Property, Hide] public DamageFloor Hazard { get; set; }
	internal PlaneMaterial Surface( bool ceiling ) => (ceiling ? Ceiling : Floor)?.GetComponent<PlaneMaterial>();

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _mover is not { Paused: false } mover || mover.Tick( Time.Delta ) ) return;
		_mover = null;
		if ( pendingSurface.IsValid() && pendingMaterial is not null ) pendingSurface.Replacement = pendingMaterial;
		if ( pendingSpecial is int special ) SetSpecial( special );
		pendingSpecial = null;
		pendingMaterial = null;
		pendingSurface = null;
	}

	private void SetSpecial( int special )
	{
		Special = special;
		if ( !Hazard.IsValid() ) return;
		Hazard.Damage = SectorSpecials.Damage( special );
		Hazard.ExitsLevel = special == (int)SectorSpecial.ExitDamage20;
		Hazard.GameObject.Enabled = Hazard.Damage > 0;
	}

	/// <summary>Moves a plane toward a height at a speed in map units per tic. True once it gets there.</summary>
	private bool MovePlane( bool ceiling, float destination, float speed, float delta, int direction = 0 )
	{
		if ( ceiling && direction < 0 ) destination = MathF.Max( destination, FloorHeight );
		float current = ceiling ? CeilingHeight : FloorHeight;
		float next = (destination - current) * direction < 0 ? destination : MathX.Approach( current, destination, speed * TicRate * delta );

		if ( ceiling ) CeilingHeight = next;
		else FloorHeight = next;

		return next == destination;
	}

	private ModelCollider ceilingCollider;

	private bool CeilingBlocked( float destination, float speed, float delta, bool damage = false )
	{
		return TouchesCeiling( MathF.Min( CeilingHeight - destination, speed * TicRate * delta ), damage );
	}

	private bool TouchesCeiling( float step, bool damage, bool risingFloor = false )
	{
		step *= Scale;
		if ( step <= 0 || !Ceiling.IsValid() ) return false;
		if ( !ceilingCollider.IsValid() ) ceilingCollider = Ceiling.GetComponent<ModelCollider>();
		if ( ceilingCollider?.Model is not { } model ) return false;

		float underside = RestCeiling * Scale - CeilingOrigin.z;
		var bounds = model.Bounds;
		var slab = new BBox( bounds.Mins.WithZ( underside - step ), bounds.Maxs.WithZ( underside ) );
		var transform = Ceiling.WorldTransform;
		var travel = transform.PointToWorld( Vector3.Up * step ) - transform.Position;
		bool blocked = false;
		foreach ( var obj in Scene.FindInPhysics( slab.Transform( transform ) ) )
		{
			var body = obj.GetComponent<Rigidbody>()?.PhysicsBody;
			if ( !body.IsValid() ) continue;
			var target = obj.GetComponentInParent<IDamageable>();
			if ( target is not { Health: > 0 } && !obj.GetComponentInParent<PlayerController>().IsValid() ) continue;

			// Sweep the actor toward the ceiling by the distance the plane would travel.
			if ( !Scene.Trace.Body( body, body.Position + travel ).IgnoreStatic().RunAll().Any( hit => hit.GameObject == Ceiling ) ) continue;
			if ( risingFloor && !Scene.Trace.Body( body, body.Position - travel ).IgnoreStatic().RunAll().Any( hit => hit.GameObject == Floor ) ) continue;
			if ( !damage ) return true;
			blocked = true;
			if ( target is { Health: > 0 } )
				target.OnDamage( new DamageInfo { Damage = 10, Attacker = GameObject, Origin = Ceiling.WorldPosition, Position = body.Position } );
		}
		return blocked;
	}

	private void Play( SoundEvent sound, bool ceiling )
	{
		var plane = ceiling ? Ceiling : Floor;
		if ( sound is not null && plane.IsValid() )
			MapAudio.Play( sound, plane.WorldPosition );
	}
}
