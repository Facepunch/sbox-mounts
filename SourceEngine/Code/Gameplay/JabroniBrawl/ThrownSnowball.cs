namespace Source1.JabroniBrawl;

public sealed class ThrownSnowball : ThrownGrenade
{
	static readonly Color Snow = new( 160 / 255f, 190 / 255f, 200 / 255f, 200 / 255f );

	protected override string ExplosionSound => null;
	protected override float TrailWidth => 16;
	protected override float TrailLife => 0.1f;
	protected override Color TrailTint => Snow.WithAlpha( 128 / 255f );

	protected override void OnContact( SceneTraceResult contact )
	{
		var target = contact.GameObject;
		var player = target?.GetComponentInParent<PlayerController>();
		var actor = player.IsValid() || target?.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() == true;
		DamageVictim( contact, [] );
		PlayImpact( contact, "JB.Projectile.Snowball.Impact", impactEffect: false );
		ShowSnow( contact.HitPosition, contact.Normal, target, actor, player?.GameObject );
		GameObject.Destroy();
	}

	protected override void Expire() => GameObject.Destroy();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowSnow( Vector3 position, Vector3 normal, GameObject target, bool actor, GameObject victim )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "jb_snowball_impact", new Transform( position, Rotation.LookAt( normal ) ), Mount.GameId );
		if ( !actor && target.IsValid() )
		{
			var decal = GameObject.GetPrefab( $"mount://{Mount.GameId}/decals/{Mount.GameId}_snowball.prefab" );
			WeaponEffects.PlaceDecal( decal, target, position, normal );
		}
		if ( victim?.GetComponent<PlayerController>() is { IsValid: true, IsProxy: false } controller )
			ScreenFade.Show( controller.Scene.Camera, Snow, 0.1f, 2.5f );
	}
}
