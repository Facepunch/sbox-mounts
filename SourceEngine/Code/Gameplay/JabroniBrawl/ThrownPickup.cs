namespace Source1.JabroniBrawl;

[Hide]
public abstract class ThrownPickup : Projectile, Component.ICollisionListener
{
	const float ThrowerDelay = 0.25f;

	protected abstract string PickupSound { get; }
	protected override float? Physical => 4;

	protected override Collider CreateCollider( float halfSize )
	{
		var model = Model.Load( $"mount://{MountName}/{ModelPath}.vmdl" );
		if ( !model.IsValid() || model.IsError || model.Physics?.Parts is not { Count: > 0 } ) return base.CreateCollider( halfSize );
		var collider = GameObject.AddComponent<ModelCollider>();
		collider.Model = model;
		return collider;
	}

	void Component.ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		var player = collision.Other.GameObject?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.GameObject == Attacker && Age < ThrowerDelay ) return;

		if ( !Collect( player ) ) return;
		PlayPickup( WorldPosition, PickupSound );
		Expire();
	}

	protected abstract bool Collect( PlayerController player );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayPickup( Vector3 position, string soundName )
	{
		if ( Sounds.Sound( soundName, Mount.GameId ) is { } sound ) Sound.Play( sound, position );
	}
}
