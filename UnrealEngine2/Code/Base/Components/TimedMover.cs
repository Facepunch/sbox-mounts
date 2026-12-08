using Sandbox;
using Sandbox.Npcs;
using System;

namespace UnrealEngine2.Base;

[Alias( "UnrealEngine2.Base.BumpMover" )]
public sealed class TimedMover : Component, Component.ICollisionListener
{
	public enum TriggerMode { Timed, Toggle, Control }
	public enum BumpType { Player, Pawn, Any }

	[Property] public Vector3[] Positions { get; set; }
	[Property] public Angles[] Rotations { get; set; }
	[Property] public BumpType Bump { get; set; }
	[Property] public float MoveTime { get; set; }
	[Property] public float StayOpenTime { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public bool Glide { get; set; }
	[Property] public bool Once { get; set; }

	[Property] public bool OpensOnBump { get; set; } = true;

	[Property] public TriggerMode Mode { get; set; }
	[Property] public int InitialKey { get; set; }

	TimeSince sinceStarted;
	bool active, opening, finished;
	float key, startKey;
	int contacts;

	protected override void OnStart()
	{
		key = InitialKey;
		opening = InitialKey > 0;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !OpensOnBump || !Networking.IsHost || collision.Other.IsTrigger ) return;
		var other = collision.Other.GameObject;
		if ( Bump != BumpType.Any && !other.GetComponentInParent<PlayerController>().IsValid()
			&& (Bump != BumpType.Pawn || !other.GetComponentInParent<BaseNpc>().IsValid()) ) return;
		Open();
	}

	internal void Open()
	{
		if ( !Networking.IsHost || finished || Positions is not { Length: >= 2 } || Rotations?.Length != Positions.Length ) return;
		if ( Mode == TriggerMode.Timed && active ) return;
		if ( Mode == TriggerMode.Control && ++contacts > 1 ) return;
		StartMove( Mode != TriggerMode.Toggle || !opening );
	}

	internal void Release()
	{
		if ( !Networking.IsHost || finished || Mode != TriggerMode.Control || contacts == 0 ) return;
		if ( --contacts == 0 ) StartMove( false );
	}

	void StartMove( bool open )
	{
		opening = open;
		startKey = key;
		sinceStarted = 0;
		active = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !active || !Networking.IsHost ) return;
		float time = sinceStarted - (opening ? Delay : 0);
		if ( time < 0 ) return;
		float duration = MathF.Max( MoveTime, 0.005f );
		int last = Positions.Length - 1;
		float destination = opening ? last : 0;
		float next = (startKey + (opening ? time : -time) / duration).Clamp( 0, last );
		bool changed = key != next;
		key = next;
		if ( next == destination )
		{
			finished = opening && Once && Mode != TriggerMode.Toggle;
			if ( opening && Mode == TriggerMode.Timed && !finished )
			{
				StartMove( false );
				sinceStarted = -StayOpenTime;
			}
			else active = false;
		}
		if ( !changed ) return;
		int index = Math.Min( (int)key, last - 1 );
		float t = key - index;
		if ( Glide ) t *= t * (3 - 2 * t);
		LocalPosition = Vector3.Lerp( Positions[index], Positions[index + 1], t );
		LocalRotation = (Rotations[index] + (Rotations[index + 1] - Rotations[index]) * t).ToRotation();
	}
}
