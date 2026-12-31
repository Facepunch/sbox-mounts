namespace Source1.JabroniBrawl;

[Hide]
public sealed class HallucinationExposure : Component
{
	const float Duration = 20;
	static readonly string[] Weapons = ["jb_weapon_pistol", "jb_weapon_xm16", "jb_weapon_svd", "jb_weapon_doublebarrel", "jb_weapon_z89"];
	TimeUntil _nextShot;
	[Sync( SyncFlags.FromHost )] TimeUntil End { get; set; }
	public bool Exposed => End > 0;

	internal static void Apply( GameObject target )
	{
		if ( !target.IsValid() || !target.GetComponent<PlayerController>().IsValid()
			|| Npcs.HealthOf( target ) is { Health: <= 0 } ) return;

		var exposure = target.Children.Select( child => child.GetComponent<HallucinationExposure>() ).FirstOrDefault( child => child.IsValid() );
		if ( exposure.IsValid() )
		{
			exposure.End = Duration;
			return;
		}

		var go = new GameObject( target, false, "Jabroni hallucinations" );
		exposure = go.AddComponent<HallucinationExposure>();
		exposure.End = Duration;
		go.Enabled = true;
		go.NetworkSpawn();
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && (!Exposed || Npcs.HealthOf( GameObject.Parent ) is { Health: <= 0 }) )
			GameObject.Destroy();
	}

	// Only the exposed player sees and hears the imaginary shooter.
	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !Exposed || _nextShot > 0 ) return;
		if ( GameObject.Parent?.GetComponent<PlayerController>() is not { IsValid: true, IsProxy: false } player ) return;

		_nextShot = Game.Random.Float( 0.3f, 1.2f );
		if ( Sandbox.Mounting.Directory.Get( Mount.GameId ) is not Mount mount ) return;
		var weapon = mount.FindWeaponScript( null, null, null, Weapons[Game.Random.Next( Weapons.Length )] );
		if ( weapon is null ) return;

		var eye = player.EyeTransform.Position;
		var direction = Rotation.From( Game.Random.Float( -25, 25 ), Game.Random.Float( 0, 360 ), 0 ).Forward;
		var trace = Scene.Trace.Ray( eye, eye + direction * Game.Random.Float( 96, 384 ) )
			.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.StartedSolid || trace.Distance < 48 ) return;

		var origin = trace.EndPosition - direction * 16;
		MountedEffects.Spawn( weapon.WorldMuzzleParticle, new Transform( origin, Rotation.LookAt( -direction ) ), Mount.GameId );
		if ( Sounds.WeaponSound( weapon, "single_shot" ) is { } sound ) Sound.Play( sound, origin );
	}
}
