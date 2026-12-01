namespace Source1.JabroniBrawl;

public sealed class ThrownFrictionGrenade : ThrownGrenade
{
	protected override Color TrailTint => new Color32( 255, 64, 255, 96 );
	protected override string ExplosionSound => "JB.Projectile.Grenade_Friction.Explode";

	protected override void OnContact( SceneTraceResult contact ) => Burst( contact );
	protected override void Expire() => Burst();

	void Burst( SceneTraceResult? contact = null )
	{
		var self = Fuse <= 0;
		var direct = contact?.GameObject?.GetComponentInParent<PlayerController>();
		if ( contact is { Hit: true, StartedSolid: false } surface )
			WorldPosition = surface.EndPosition + surface.Normal * 0.6f;

		var rotation = contact is { Hit: true } hit ? Rotation.LookAt( hit.Normal ) * Rotation.FromPitch( 90 ) : Rotation.Identity;
		ShowBurst( WorldPosition, rotation, self );

		if ( self )
		{
			if ( Attacker?.GetComponentInParent<PlayerController>() is { IsValid: true } holder )
				FrictionEffect.Apply( holder, Attacker, Weapon, direct: false, self: true );
		}
		else
		{
			foreach ( var player in Scene.FindInPhysics( new Sphere( WorldPosition, Radius ) )
				.Select( hit => hit.GetComponentInParent<PlayerController>() ).Where( player => player.IsValid() ).Distinct() )
			{
				var target = player.GameObject;
				var position = target.GetBounds().ClosestPoint( WorldPosition );
				var ray = Scene.Trace.Ray( WorldPosition, position ).IgnoreGameObjectHierarchy( GameObject )
					.IgnoreGameObjectHierarchy( target ).WithoutTags( "projectile", "trigger" ).Run();
				if ( ray.Hit && player != direct ) continue;
				FrictionEffect.Apply( player, Attacker, Weapon, player == direct, self: false );
			}
		}

		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBurst( Vector3 position, Rotation rotation, bool self )
	{
		if ( Application.IsDedicatedServer ) return;
		var effect = self ? "jb_weapon_fricnade_explode_red" : "jb_weapon_fricnade_explode";
		MountedEffects.Spawn( effect, new Transform( position, rotation ), MountName );
		if ( Sounds.Sound( ExplosionSound, MountName ) is { } sound ) Sound.Play( sound, position );
	}
}
