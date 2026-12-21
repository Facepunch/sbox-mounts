namespace Quake.Mods.Mg3;

public sealed partial class DancingGod
{
	[Property] public Color32[] TeleportColors { get; set; }
	[Property] public Color32[] EyeDeathColors { get; set; }
	[Property] public Model Eye { get; set; }
	[Property] public Model Sphere { get; set; }

	private int vortexSide = -1;

	private void SpawnEye( int side )
	{
		if ( Eye is not { IsError: false } || Sphere is not { IsError: false } ) return;
		var position = WorldPosition + WorldRotation.Forward * 200 + WorldRotation.Up * 80 + WorldRotation.Right * (300 * side);
		var go = CreateEye( position, "Blaster eye" );
		var eye = go.AddComponent<BlasterEye>();
		eye.Boss = this;
		eye.Side = side;
		if ( Level.IsValid() ) Level.TotalMonsters++;
		if ( Networking.IsActive ) go.NetworkSpawn();
		ShowEyeArrival( position );
		Telefrag.Place( go, position, new BBox( new Vector3( -32, -32, -24 ), new Vector3( 32, 32, 64 ) ), false );
	}

	private GameObject CreateEye( Vector3 position, string name )
	{
		var go = new GameObject( true, name ) { WorldPosition = position, WorldRotation = WorldRotation };
		go.Tags.Add( "quake_boss_eye", "quake_oldone_family" );
		go.AddComponent<ModelRenderer>().Model = Eye;
		var hull = go.AddComponent<BoxCollider>();
		hull.Static = true;
		hull.Center = Vector3.Up * 20;
		hull.Scale = new Vector3( 64, 64, 88 );
		return go;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowEyeArrival( Vector3 position )
	{
		if ( !Application.IsHeadless && TeleportColors is { Length: > 0 } ) Splash.Teleport( position, TeleportColors );
	}

	internal GameObject Target => enemy;
}

[Hide]
public sealed class BlasterEye : Component, Component.IDamageable
{
	internal DancingGod Boss { get; set; }
	internal int Side { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 120;
	public float MaxHealth => 120;
	private int shots;
	private TimeUntil nextShot = 2;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Boss.IsValid() || Boss.Health <= 0 ) { Remove(); return; }
		if ( nextShot > 0 || !Boss.Target.IsValid() ) return;
		var aim = (Boss.Target.WorldPosition + Vector3.Up * 24 - WorldPosition).Normal;
		var direction = (aim + Vector3.Cross( aim, Vector3.Up ) * (System.MathF.Cos( shots * 15 ) * 0.5f * Side)).Normal;
		if ( !direction.IsNearlyZero() )
		{
			WorldRotation = Rotation.LookAt( direction );
			Nail.Launch( GameObject, GameObject, Boss.Sphere, new Transform( WorldPosition + direction * 8, WorldRotation ), 15, 500, immuneTag: "quake_dancing_god" );
			if ( Boss.ShotSound is not null ) MapAudio.Play( Boss.ShotSound, WorldPosition );
		}
		nextShot = 0.2f;
		if ( ++shots == 73 ) Remove();
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Health <= 0 || hit.Damage <= 0 ) return;
		Health -= DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( Health <= 0 ) Remove();
	}

	private void Remove()
	{
		if ( Boss.IsValid() )
		{
			if ( Boss.Level.IsValid() ) Boss.Level.MonsterKilled();
			PaletteBurst.Show( WorldPosition, Boss.EyeDeathColors );
		}
		GameObject.Destroy();
	}
}
