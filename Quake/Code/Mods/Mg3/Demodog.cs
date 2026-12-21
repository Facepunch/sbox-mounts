namespace Quake.Mods.Mg3;

internal sealed class DemodogPrefab( string game ) : DogPrefab( game, "progs/dog_explosive.mdl", "Demodog" )
{
	protected override Dog CreateDog( GameObject go ) => go.AddComponent<Demodog>();
	protected override LeapContact CreateContact( GameObject go ) => go.AddComponent<DemodogContact>();

	// The retail model labels every pose fr_N. Its animation states select these inclusive frame ranges.
	protected override string Sequence( string name ) => name switch
	{
		"attack" => "0-7", "death" => "8-16", "deathb" => "17-25",
		"pain" => "26-31", "painb" => "32-47", "run.loop" => "48-59.loop",
		"leap" => "60-68", "stand.loop" => "69-77.loop", "walk.loop" => "78-85.loop", _ => name
	};

	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		base.Configure( go, renderer, path, game );
		var dog = go.GetComponent<Demodog>( true );
		if ( Host.AssetPath( game, "progs/grenade.mdl", "vmdl" ) is { } grenade ) dog.Grenade = Model.Load( grenade );
		string Sound( string name ) => Host.AssetPath( game, $"sound/weapons/{name}.wav", "vsnd" );
		dog.FireSound = Sound( "grenade" );
		dog.BounceSound = Sound( "bounce" );
		dog.ExplosionSound = Sound( "r_exp3" );
		dog.ExplosionSprite = Host.AssetPath( game, "progs/s_explod.spr", "sprite" );
	}
}

[Hide]
public sealed class DemodogContact : LeapContact
{
	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !InFlight || !Monster.IsValid() || Monster.Health <= 0 ) return;
		var velocity = GetComponent<Rigidbody>().Velocity;
		if ( velocity.LengthSquared <= Speed * Speed ) return;
		// The player controller can pass through an NPC without a rigidbody collision event.
		var hull = GetComponent<BoxCollider>();
		var bounds = BBox.FromPositionAndSize( hull.Center, hull.Scale );
		var hit = Scene.Trace.Box( bounds, WorldPosition, WorldPosition + velocity * Time.Delta )
			.WithTag( "player" ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( hit.GameObject.IsValid() ) OnContact( hit.GameObject );
	}

	protected override void OnContact( GameObject target )
	{
		base.OnContact( target );
		if ( target.GetComponentInParent<PlayerController>() is { } player )
			((IDamageable)Monster).OnDamage( new DamageInfo( 200, player.GameObject, player.GameObject ) );
	}
}

public sealed class Demodog : Dog
{
	[Property] public Model Grenade { get; set; }
	[Property] public string FireSound { get; set; }
	[Property] public string BounceSound { get; set; }
	[Property] public string ExplosionSound { get; set; }
	[Property] public string ExplosionSprite { get; set; }
	protected override float GibThreshold => float.PositiveInfinity;

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && Grenade is { IsError: false } )
		{
			int count = Level.IsValid() && Level.Skill == Skill.Nightmare && Game.Random.Float() > 0.7f ? 4 : 3;
			for ( int i = 0; i < count; i++ )
			{
				var velocity = WorldRotation.Forward * 100 + new Vector3( i == 3 ? 0 : Game.Random.Float( -150, 150 ),
					i == 3 ? 0 : Game.Random.Float( -150, 150 ), Game.Random.Float( 300, 450 ) );
				var go = new GameObject( false, "Grenade" ) { WorldPosition = WorldPosition + Vector3.Up * 24, WorldRotation = Rotation.LookAt( velocity ) };
				go.Tags.Add( "projectile" );
				go.AddComponent<TrailModelRenderer>().Model = Grenade;
				var shot = go.AddComponent<LauncherProjectile>();
				shot.Grenade = true;
				shot.Attacker = GameObject;
				shot.BlastDamage = 60;
				shot.Fuse = Game.Random.Float( 2.25f, 2.75f );
				shot.ExplosionSound = ExplosionSound;
				shot.ExplosionSprite = ExplosionSprite;
				shot.BounceSound = BounceSound;
				shot.StartFlight( velocity );
			}
			PlayVoice( FireSound );
		}
		base.OnDeath( death );
	}
}
