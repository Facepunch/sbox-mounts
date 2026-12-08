namespace GoldSrc.HalfLife;

[Hide]
public sealed class GargantuaDeathEffect : Component
{
	TimeSince _age;
	int _explosions;
	bool _burst;
	HalfLifeMount _mount;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Begin( Transform transform )
	{
		var go = new GameObject( false, "Gargantua death effects" );
		go.WorldTransform = transform;
		go.NetworkMode = NetworkMode.Never;
		go.AddComponent<GargantuaDeathEffect>();
		go.Enabled = true;
	}

	protected override void OnStart()
	{
		_mount = Sandbox.Mounting.Directory.Get( "hl1" ) as HalfLifeMount;
		if ( _mount is null ) { GameObject.Destroy(); return; }
		_age = 0;
		var go = new GameObject( GameObject, true, "streak_spiral" );
		go.WorldPosition = WorldPosition + WorldRotation.Forward * 100;
		var spiral = go.AddComponent<StreakSpiral>();
		spiral.Height = 214 * 0.6f;
		spiral.Radius = 125;
		spiral.Duration = 1.5f;
	}

	protected override void OnUpdate()
	{
		while ( _explosions < 4 && _age >= _explosions * 0.6f ) Explosion( _explosions++ );
		if ( !_burst && _age >= 1.6f )
		{
			_burst = true;
			BreakModel();
		}
		if ( _age < 2.5f ) return;
		SmokeEmitter.Emit( WorldPosition, 46 );
		GameObject.Destroy();
	}

	async void Explosion( int index )
	{
		var magnitude = 60 + index * 40;
		var scale = System.MathF.Max( 1, (magnitude - 50) * 0.06f );
		var point = WorldPosition + new Vector3( Game.Random.Float( -70, 70 ), Game.Random.Float( -70, 70 ), 32 + index * 15 );
		var hit = Scene.Trace.Ray( point + Vector3.Up * 8, point + Vector3.Down * 32 ).WithoutTags( "npc", "player", "debris", "ragdoll", "trigger" ).Run();
		if ( hit.Hit )
		{
			ImpactDecal.Place( hit.EndPosition, hit.Normal, $"scorch{Game.Random.Int( 1, 2 )}", 48 );
			point = hit.EndPosition + hit.Normal * ((magnitude - 24) * 0.6f);
		}
		Blast.SpriteEffect( "Gargantua explosion", "zerogxplode", point, scale, 15 );
		NpcAudio.Play( _mount.NpcAudio.Find( $"weapons/explode{Game.Random.Int( 3, 5 )}.wav" ), point, attenuation: 0.3f );
		var showers = Game.Random.Int( 0, 3 );
		for ( int i = 0; i < showers; i++ ) SparkShower.Spawn( point, hit.Normal, _mount );
		await GameTask.DelaySeconds( 0.3f );
		if ( IsValid ) Blast.SmokePuff( "Gargantua explosion smoke", point + Vector3.Up * 20, scale );
	}

	void BreakModel()
	{
		var model = Model.Load( "mount://hl1/valve/models/metalplategibs.mdl.vmdl" );
		if ( !model.IsValid() || model.IsError || model.Parts.All.FirstOrDefault() is not { } part ) return;
		for ( int i = 0; i < 10; i++ )
		{
			var velocity = new Vector3( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), Game.Random.Float( 0, 1 ) ) * Game.Random.Float( 300, 500 );
			Gib.Spawn( model, part.Name, 0, WorldPosition, velocity, Npc.BloodColor.Yellow, 1.25f );
		}
		var extent = new Vector3( 100, 100, 64 );
		var hull = new BBox( -extent, extent ) + WorldPosition;
		for ( int i = 0; i < 50; i++ )
		{
			for ( int attempt = 0; attempt < 32; attempt++ )
			{
				var point = hull.RandomPointInside;
				if ( Scene.Trace.Ray( point, point + Vector3.Up ).WithoutTags( "npc", "player", "trigger", "debris", "ragdoll" ).Run().StartedSolid ) continue;
				// TE_BREAKMODEL encodes random velocity in tens of units per second.
				var velocity = new Vector3( Game.Random.Float( -2000, 2000 ), Game.Random.Float( -2000, 2000 ), Game.Random.Float( 0, 2000 ) );
				Gib.Spawn( model, part.Name, Game.Random.Int( 0, part.Choices.Count - 1 ), point, velocity, Npc.BloodColor.None, Game.Random.Float( 2, 3 ), fleshShard: true );
				break;
			}
		}
	}
}
