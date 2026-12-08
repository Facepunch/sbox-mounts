using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2;

public sealed class MapDoor : Component, Component.IPressable, Component.ICollisionListener
{
	[Property] public Vector3 FrontOffset { get; set; }
	[Property] public Vector3 BackOffset { get; set; }
	[Property] public Angles FrontAngles { get; set; }
	[Property] public Angles BackAngles { get; set; }
	[Property] public float MoveTime { get; set; } = 1;
	[Property] public bool Glide { get; set; }
	[Property] public bool FrontLocked { get; set; }
	[Property] public bool BackLocked { get; set; }
	[Property] public bool StaysLocked { get; set; }

	Transform closed;
	Vector3 offset;
	Angles angles;
	TimeSince sinceOpened;
	bool moving;

	protected override void OnStart() => closed = LocalTransform;

	bool IPressable.Press( IPressable.Event e )
	{
		Open( e.Source.GameObject );
		return true;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		var other = collision.Other.GameObject;
		if ( Networking.IsHost && (other.GetComponentInParent<PlayerController>().IsValid() || other.GetComponentInParent<BaseNpc>().IsValid()) )
			Open( other );
	}

	[Rpc.Host]
	void Open( GameObject user )
	{
		if ( moving || !user.IsValid() ) return;
		bool back = (WorldPosition - user.WorldPosition).Dot( WorldRotation.Forward ) > 0;
		if ( back ? BackLocked : FrontLocked ) return;
		if ( !StaysLocked ) FrontLocked = BackLocked = false;
		offset = back ? BackOffset : FrontOffset;
		angles = back ? BackAngles : FrontAngles;
		sinceOpened = 0;
		moving = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !moving || !Networking.IsHost ) return;
		float time = sinceOpened;
		float duration = System.MathF.Max( MoveTime, 0.005f );
		float t = time <= duration ? time / duration : (2 * duration + 4 - time) / duration;
		t = t.Clamp( 0, 1 );
		if ( Glide ) t = t * t * (3 - 2 * t);
		LocalPosition = closed.Position + offset * t;
		LocalRotation = (closed.Rotation.Angles() + angles * t).ToRotation();
		if ( time >= 2 * duration + 4 ) moving = false;
	}
}
