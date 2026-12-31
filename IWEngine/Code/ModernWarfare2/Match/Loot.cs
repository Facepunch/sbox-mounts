namespace IWEngine.ModernWarfare2;

/// <summary>What the dead leave on the ground: their gun.</summary>
[Title( "Modern Warfare 2 Loot" ), Category( "Modern Warfare 2" ), Icon( "medical_services" )]
public sealed class Loot : Component
{
	internal const float Reach = 40, GunReach = 64;
	const float LifeTime = 60;
	const string GunSound = "weap_pickup";

	/// <summary>The name of a gun.</summary>
	[Sync( SyncFlags.FromHost )] internal string Thing { get; set; }
	/// <summary>The colours of it.</summary>
	[Sync( SyncFlags.FromHost )] internal int Camo { get; set; }
	/// <summary>Who had it, on the host.</summary>
	internal Guid From { get; private set; }
	internal TimeSince Age { get; private set; } = 0;
	internal bool IsGone { get; private set; }

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	internal string Title => Mount?.GetGun( Thing )?.Title;

	internal static void Drop( Scene scene, Vector3 at, string what, int camo = 0, Guid from = default )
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
		var loot = thing.AddComponent<Loot>();
		(loot.Thing, loot.Camo, loot.From) = (what, camo, from);
		thing.Enabled = true;
		thing.NetworkSpawn();
	}

	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer && Mount?.GetGun( Thing ) is { } kind ) _ = Show( kind );
	}

	async Task Show( GunKind kind )
	{
		var model = await kind.LoadWorldAsync( Camo );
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
