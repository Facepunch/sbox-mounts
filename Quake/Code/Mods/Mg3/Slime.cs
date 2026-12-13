namespace Quake.Mods.Mg3;

public sealed class Slime : Spawn
{
	internal const string Item = "npcs/slime.prefab";
	[Property] public Model Spike { get; set; }
	[Property] public string ChildPrefab { get; set; }
	[Property] public int Generations { get; set; } = 2;

	protected override SpawnExplosion AddExplosion( GameObject corpse )
	{
		if ( Generations <= 0 || Spike is not { IsError: false } ) return base.AddExplosion( corpse );
		var blast = corpse.AddComponent<SlimeExplosion>();
		blast.Spike = Spike;
		blast.Prefab = ChildPrefab;
		blast.Remaining = Generations - 1;
		blast.Level = Level;
		blast.Target = Enemy;
		return blast;
	}
}

[Hide]
public sealed class SlimeExplosion : SpawnExplosion
{
	internal Model Spike;
	internal string Prefab;
	internal int Remaining;
	internal LevelTransition Level;
	internal GameObject Target;

	protected override void OnExploded()
	{
		float offset = 180 + Game.Random.Float( -20, 20 );
		if ( Game.Random.Float() > 0.7f )
		{
			offset = 120 + Game.Random.Float( -20, 20 );
			Launch( -offset );
		}
		Launch( Game.Random.Float( -20, 20 ) );
		Launch( offset );
	}

	private void Launch( float yaw )
	{
		var direction = (WorldRotation * Rotation.FromYaw( yaw )).Forward;
		var go = new GameObject( true, "Slime spike" ) { WorldPosition = WorldPosition - Travel * 8 + Vector3.Up * 16 };
		go.Tags.Add( "projectile" );
		go.AddComponent<ModelRenderer>().Model = Spike;
		var seed = go.AddComponent<SlimeSpike>();
		seed.Velocity = (direction * 200).WithZ( 200 );
		seed.Prefab = Prefab;
		seed.Remaining = Remaining;
		seed.Level = Level;
		seed.Target = Target;
		seed.Sound = Sound;
		seed.Sprite = Sprite;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}
}

[Hide]
public sealed class SlimeSpike : Component
{
	internal Vector3 Velocity;
	internal string Prefab, Sound, Sprite;
	internal int Remaining;
	internal LevelTransition Level;
	internal GameObject Target;
	private TimeSince age = 0;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( age >= 5 ) { GameObject.Destroy(); return; }
		Velocity += Vector3.Down * (800 * Time.Delta);
		WorldRotation *= Rotation.From( 300 * Time.Delta, 300 * Time.Delta, 300 * Time.Delta );
		var hit = ProjectileTrace.Move( this, Velocity.Normal, Velocity.Length * Time.Delta, GameObject );
		if ( !hit.Hit && !hit.StartedSolid ) return;

		bool damage = hit.GameObject?.GetComponentInParent<IDamageable>() is { Health: > 0 };
		var feet = WorldPosition + Vector3.Up;
		var blocked = Scene.Trace.Box( new BBox( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 56 ) ), feet, feet )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().StartedSolid;
		if ( damage || blocked )
		{
			if ( damage ) Blast.Damage( this, GameObject, WorldPosition, 120 );
			if ( Sound is not null ) MapAudio.Play( Sound, WorldPosition );
			if ( Sprite is not null ) Blast.Show( Sprite, WorldPosition - Velocity.Normal * 8 );
		}
		else if ( Prefab is not null && PrefabFile.Load( Prefab ) is { } resource )
		{
			var child = GameObject.Clone( resource, new Transform( feet, Rotation.FromYaw( Game.Random.Float( -180, 180 ) ) ) );
			var slime = child.GetComponent<Slime>();
			slime.Generations = Remaining;
			slime.Level = Level;
			if ( Level.IsValid() ) Level.TotalMonsters++;
			if ( Networking.IsActive ) child.NetworkSpawn();
			if ( Target.IsValid() ) slime.Wake( Target );
		}
		GameObject.Destroy();
	}
}
