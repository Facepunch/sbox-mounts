using Sandbox.Npcs.Schedules;

namespace Doom;

public sealed class PainElemental : Beast
{
	[Property] public string SoulPath { get; set; }
	[Property] public float UnitScale { get; set; }
	protected override int PainTics => 12;
	protected override float CorpseLifetime => 48f / 35;
	private GameObject target;
	private bool pending;

	internal void WindUp( GameObject enemy )
	{
		if ( pending ) Release();
		if ( pending || !enemy.IsValid() || PainUntil > 0 ) return;
		target = enemy;
		AttackStarted = 0;
		pending = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( pending ) Release();
	}

	private void Release()
	{
		if ( AttackStarted is not { } elapsed || elapsed < 15f / 35 ) return;
		pending = false;
		if ( !target.IsValid() || Health <= 0 ) return;
		var forward = (target.WorldPosition - WorldPosition).WithZ( 0 );
		if ( forward.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( forward.Normal );
		SpawnSoul( GameObject, SoulPath, UnitScale, WorldRotation, target );
	}

	protected override void OnPain()
	{
		base.OnPain();
		pending = false;
	}

	protected override GameObject CreateRagdoll()
	{
		var corpse = base.CreateRagdoll();
		if ( Networking.IsHost && corpse.IsValid() )
			_ = ReleaseOnDeath( corpse, SoulPath, UnitScale, target );
		return corpse;
	}

	private static async Task ReleaseOnDeath( GameObject corpse, string path, float scale, GameObject enemy )
	{
		await GameTask.DelaySeconds( 32f / 35 );
		if ( !corpse.IsValid() || !Networking.IsHost ) return;
		for ( int yaw = 90; yaw <= 270; yaw += 90 )
			SpawnSoul( corpse, path, scale, corpse.WorldRotation * Rotation.FromYaw( yaw ), enemy );
	}

	private static void SpawnSoul( GameObject source, string path, float scale, Rotation rotation, GameObject enemy )
	{
		if ( path is null || source.Scene.GetAllComponents<LostSoul>().Take( 21 ).Count() >= 21 ) return;
		var prefab = GameObject.GetPrefab( path );
		if ( !prefab.IsValid() || prefab.GetComponent<BoxCollider>() is not { } hull ) return;
		var start = source.WorldPosition + Vector3.Up * (8 * scale);
		var end = start + rotation.Forward * (4 * scale + 1.5f * (31 * scale + hull.Scale.x / 2));
		var hit = source.Scene.Trace.Box( Hull( hull ).Grow( -0.1f ), start, end )
			.IgnoreGameObjectHierarchy( source ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit || hit.StartedSolid ) return;
		var skull = prefab.Clone( new Transform( end, rotation ) );
		if ( Networking.IsActive ) skull.NetworkSpawn();
		if ( enemy.IsValid() ) skull.GetComponent<LostSoul>()?.Charge( enemy );
	}

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 6;
		if ( AttackStarted is { } elapsed && elapsed < 15f / 35 ) return 3 + (int)(elapsed * 35) / 5;
		return moving ? tic / 6 % 3 : 0;
	}
}

public sealed class SoulAttack : MonsterAttack
{
	public override void PrimaryAttack()
	{
		if ( Networking.IsHost && Holder is PainElemental elemental && elemental.ActiveSchedule is CombatEngageSchedule fight )
			elemental.WindUp( fight.Target );
	}
}
