namespace IWEngine.CallOfDuty2;

/// <summary>What the dead leave on the ground: their gun.</summary>
[Title( "Call of Duty 2 Loot" ), Category( "Call of Duty 2" ), Icon( "medical_services" )]
public sealed class Loot : Component
{
	internal const float Reach = 40, GunReach = 64;
	const float LifeTime = 60;
	const string GunSound = "weap_pickup";

	/// <summary>The name of a gun.</summary>
	[Sync( SyncFlags.FromHost )] internal string Thing { get; set; }
	internal TimeSince Age { get; private set; } = 0;
	internal bool IsGone { get; private set; }

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	internal string Title => Mount?.GetGun( Thing )?.Title;

	internal static void Drop( Scene scene, Vector3 at, string what )
	{
		var ground = scene.Trace.Ray( at + Vector3.Up * 24, at + Vector3.Down * 400 ).WithoutTags( "player", "playercontroller", "npc", "trigger", "playerclip", "ragdoll", EnemySoldier.PassableTag ).IgnoreDynamic().Run();
		if ( !ground.Hit ) return;
		var thing = scene.CreateObject( false );
		thing.Name = "Loot";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		// Guns lie flat on their side
		var flat = Rotation.LookAt( Vector3.VectorPlaneProject( Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward, ground.Normal ), ground.Normal );
		thing.WorldTransform = new Transform( ground.HitPosition + ground.Normal * 1.5f, flat * Rotation.FromRoll( 90 ) );
		thing.AddComponent<Loot>().Thing = what;
		thing.Enabled = true;
		thing.NetworkSpawn();
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount || mount.GetGun( Thing )?.WorldModelPath is not { } path ) return;
		_ = Show( path );
	}

	async Task Show( string path )
	{
		var model = await PreparedModel.LoadAsync( path );
		if ( this.IsValid() && model.IsValid() && !model.IsError ) AddComponent<ModelRenderer>().Model = model;
	}

	protected override void OnFixedUpdate()
	{
		if ( !IsProxy && Age > LifeTime ) GameObject.Destroy();
	}

	/// <summary>Someone has it now.</summary>
	internal void Take( PlayerController taker )
	{
		IsGone = true;
		Hear( GunSound, taker.WorldPosition );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Hear( string sound, Vector3 at ) => Mount?.Sounds?.PlayAt( sound, at + Vector3.Up * 30 );
}
