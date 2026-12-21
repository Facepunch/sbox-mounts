namespace Doom;

public sealed class SpawnShooter : Component
{
	internal static readonly int[] MonsterIds = [3001, 3002, 58, 71, 3005, 64, 66, 68, 67, 69, 3003];
	[Property] public string[] Monsters { get; set; }
	[Property] public string CubePath { get; set; }
	[Property] public float UnitScale { get; set; }
	[Property] public SoundEvent WakeSound { get; set; }
	[Property] public SoundEvent SpitSound { get; set; }
	[Property] public GameObject[] Targets { get; set; } = [];
	private bool awake;
	private int next;
	private TimeUntil timer;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || timer > 0 ) return;
		if ( Targets.Length == 0 ) return;
		if ( !awake )
		{
			timer = 10f / 35;
			var eye = WorldPosition + Vector3.Up * (32 * UnitScale);
			if ( !Scene.GetAllComponents<PlayerController>().Any( p => !Scene.Trace.Ray( eye, p.EyePosition )
				.IgnoreGameObjectHierarchy( p.GameObject ).WithoutTags( "trigger" ).Run().Hit ) ) return;
			awake = true;
			MapAudio.PlayGlobal( WakeSound );
			timer = 181f / 35;
			return;
		}
		timer = 150f / 35;
		if ( CubePath is null ) return;
		var target = Targets[next];
		next = (next + 1) % Targets.Length;
		if ( !target.IsValid() || GameObject.GetPrefab( CubePath ) is not { } prefab ) return;
		var roll = Game.Random.Int( 0, 255 );
		int index = roll switch { < 50 => 0, < 90 => 1, < 120 => 2, < 130 => 3, < 160 => 4, < 162 => 5,
			< 172 => 6, < 192 => 7, < 222 => 8, < 246 => 9, _ => 10 };
		var cube = prefab.Clone( new Transform( WorldPosition + Vector3.Up * (32 * UnitScale) ) );
		var flight = cube.GetComponent<SpawnCube>();
		flight.Target = target;
		flight.MonsterPath = Monsters[index];
		if ( Networking.IsActive ) cube.NetworkSpawn();
		MapAudio.PlayGlobal( SpitSound );
	}
}

public sealed class SpawnCube : Component
{
	internal static readonly ThingType Cube = new( -14, "spawn_cube", ThingCategory.Decoration, "BOSF", "ABCD", 3, Flags: ThingTypeFlags.Bright );
	internal static readonly ThingType Fire = new( -15, "spawn_fire", ThingCategory.Effect, "FIRE", "ABCDEFGH", 4, Flags: ThingTypeFlags.Bright );
	[Property] public string FirePath { get; set; }
	[Property] public SoundEvent TravelSound { get; set; }
	[Property] public SoundEvent ArrivalSound { get; set; }
	[Property] public float Speed { get; set; }
	internal GameObject Target { get; set; }
	internal string MonsterPath { get; set; }
	private TimeUntil sound;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Target.IsValid() ) { GameObject.Destroy(); return; }
		var delta = Target.WorldPosition - WorldPosition;
		float distance = delta.WithZ( 0 ).Length;
		float step = Speed * Time.Delta;
		if ( distance > step )
		{
			WorldPosition += delta * (step / distance);
			if ( sound <= 0 )
			{
				MapAudio.Play( TravelSound, WorldPosition );
				sound = 12f / 35;
			}
			return;
		}

		var arrival = new Transform( Target.WorldPosition );
		MapAudio.Play( ArrivalSound, arrival.Position );
		if ( FirePath is not null && GameObject.GetPrefab( FirePath ) is { } fire )
		{
			var effect = fire.Clone( arrival );
			if ( Networking.IsActive ) effect.NetworkSpawn();
		}
		if ( MonsterPath is not null && GameObject.GetPrefab( MonsterPath ) is { } prefab && prefab.GetComponent<Monster>().IsValid() )
		{
			if ( prefab.GetComponent<BoxCollider>() is { } hull )
			{
				var local = Monster.Hull( hull );
				var bounds = new BBox( arrival.Position + local.Mins, arrival.Position + local.Maxs );
				TeleportDestination.Clear( GameObject, bounds, true );
			}
			var monster = prefab.Clone( arrival );
			if ( Networking.IsActive ) monster.NetworkSpawn();
		}
		GameObject.Destroy();
	}
}
