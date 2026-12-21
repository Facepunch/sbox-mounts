using Door = Sandbox.Mapping.Door;

namespace Quake;

[Hide]
public sealed class DoorField : Component, Component.ITriggerListener
{
	[Property] public Door Door { get; set; }
	[Property] public BoxCollider Field { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public bool Toggle { get; set; }

	private TimeUntil nextTouch;
	private TimeUntil closeAt;
	private bool active;
	private bool reachedTop;
	private bool occupied;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( Networking.IsHost && Door.IsValid() && nextTouch <= 0 ) Touch( other );
	}

	private bool Touch( Collider other )
	{
		if ( !other.IsValid() || other.GetComponentsInParent<IDamageable>().FirstOrDefault( x => x.Health > 0 ) is not Component actor )
			return false;

		if ( Toggle ) Door.Toggle( actor.GameObject );
		else Door.Open( actor.GameObject );
		nextTouch = 1f;
		closeAt = Wait;
		active = true;
		occupied = true;
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !active || !Networking.IsHost || !Door.IsValid() || !Field.IsValid() ) return;

		if ( occupied && nextTouch <= 0 )
		{
			occupied = false;
			foreach ( var other in Field.Touching )
				if ( Touch( other ) ) break;
			if ( !occupied && (Toggle || Wait < 0) ) active = false;
		}

		if ( Toggle || Wait < 0 || Door.State != Door.DoorState.Open ) return;
		if ( !reachedTop )
		{
			reachedTop = true;
			closeAt = Wait;
		}
		if ( closeAt > 0 ) return;
		Door.Close();
		reachedTop = false;
		active = false;
	}
}
