using Sandbox.Npcs;

namespace Source1.JabroniBrawl;

public sealed class ThrownFlashbang : ThrownGrenade
{
	const float BlindTime = 6;
	const float FadeTime = BlindTime * 0.3f;
	const float BurnTime = 10;
	const string DetonationSound = "JB.Projectile.Flashbang.Explode";

	protected override Color TrailTint => new Color32( 140, 140, 200, 64 );
	protected override string BounceSound => "JB.Projectile.Flashbang.Bounce";
	protected override string ExplosionSound => DetonationSound;
	internal bool ContactDetonation { get; set; }

	protected override void OnContact( SceneTraceResult contact )
	{
		if ( !ContactDetonation )
		{
			base.OnContact( contact );
			return;
		}
		WorldPosition = contact.EndPosition + contact.Normal * 0.6f;
		IgniteContact( contact.GameObject );
		Flash();
	}

	void IgniteContact( GameObject contact )
	{
		if ( !contact.IsValid() ) return;
		var player = contact.GetComponentInParent<PlayerController>();
		var npc = contact.GetComponentInParent<BaseNpc>();
		var actor = player?.GameObject ?? npc?.GameObject;
		if ( actor.IsValid() )
		{
			if ( Npcs.HealthOf( actor ) is not { Health: <= 0 } )
				IncendiaryBurn.Ignite( actor, Attacker, Weapon?.GameObject, BurnTime );
			return;
		}

		var prop = contact.GetComponentInParent<Prop>();
		if ( prop is { IsValid: true, Health: > 0 } && prop.Model?.GetData<PropDamageModifiers>()?.FireResistant != true )
			PropFire.Ignite( prop, BurnTime );
	}

	protected override void Expire()
	{
		var ground = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "projectile", "trigger" ).Run();
		if ( ground.Hit && !ground.StartedSolid ) WorldPosition = ground.EndPosition + ground.Normal * 0.6f;
		Flash();
	}

	void Flash()
	{
		var origin = WorldPosition;
		PresentBurst( origin, MountName );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( IsExposed( player, origin ) ) Blind( player );
		}
		GameObject.Destroy();
	}

	bool IsExposed( PlayerController player, Vector3 origin )
	{
		if ( !player.Active || Npcs.HealthOf( player.GameObject ) is { Health: <= 0 } ) return false;
		var center = player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f);
		if ( origin.DistanceSquared( center ) > Radius * Radius ) return false;

		var direction = (center - origin).Normal;
		var hit = Scene.Trace.Ray( origin + direction * 6, center )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( player.GameObject )
			.WithoutTags( "projectile", "trigger" ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Blind( PlayerController player )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() || player.IsProxy || !player.UseCameraControls ) return;
		ScreenFade.Show( player.Scene.Camera, Color.White, BlindTime - FadeTime, FadeTime, afterimage: true );
		Css.EarRing.Play( 1.6f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PresentBurst( Vector3 origin, string mount )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Sounds.Sound( DetonationSound, mount ) is { } sound ) Sound.Play( sound, origin );
		MountedEffects.Spawn( "camflash", new Transform( origin ), mount );

		var go = new GameObject( false, "Jabroni flashbang light" ) { NetworkMode = NetworkMode.Never, WorldPosition = origin };
		var light = go.AddComponent<PointLight>();
		light.Radius = 500;
		light.LightColor = Color.White * 4;
		light.Shadows = false;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.1f;
		go.Enabled = true;
	}
}
