namespace Doom.LegacyOfRust;

public sealed class BurningImpact : Component
{
	[Property] public bool Incinerator { get; set; }
	[Property] public float Range { get; set; }
	[Property] public SoundEvent[] Crackles { get; set; }
	private GameObject attacker;
	private TimeSince? elapsed;
	private int pulse;
	private float fallSpeed;
	private bool grounded;
	private static readonly int[] IncineratorPulseTics = [1, 6, 13, 18, 25, 30];
	private static readonly int[] Sounds = [-1, 2, 1, 2, 0, 1, 0, 1, 2];

	internal void Ignite( GameObject source )
	{
		attacker = source;
		elapsed = 0;
		PlayCrackle( -1 );
		if ( !Incinerator ) Burn();
	}

	protected override void OnFixedUpdate()
	{
		if ( elapsed is not { } time ) return;
		if ( !Incinerator && !grounded )
		{
			fallSpeed += Scene.PhysicsWorld.Gravity.z * Time.Delta;
			var floor = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Up * (fallSpeed * Time.Delta) )
				.WithoutTags( "trigger", "player", "npc" ).Run();
			grounded = floor.Hit || floor.StartedSolid;
			WorldPosition = floor.EndPosition;
		}
		if ( Incinerator )
		{
			while ( pulse < IncineratorPulseTics.Length && time >= IncineratorPulseTics[pulse] / 35f ) Burn();
		}
		else while ( pulse < 10 && time >= pulse * 12f / 35 ) Burn();
	}

	private void PlayCrackle( int index )
	{
		if ( Crackles is not { Length: 3 } ) return;
		var sound = Crackles[index < 0 ? Game.Random.Int( 0, 1 ) : index];
		if ( sound is not null ) MapAudio.Play( sound, WorldPosition );
	}

	private void Burn()
	{
		if ( Incinerator && pulse == 3 ) PlayCrackle( 2 );
		if ( !Incinerator && pulse > 0 && pulse < Sounds.Length ) PlayCrackle( Sounds[pulse] );
		bool sparePlayers = Incinerator && pulse % 2 == 0;
		pulse++;
		var origin = WorldPosition + Vector3.Up;
		var targets = Scene.FindInPhysics( new Sphere( origin, Range ) )
			.Select( obj => obj.GetComponentInParent<IDamageable>() ).OfType<Component>().Distinct();
		foreach ( var target in targets )
		{
			if ( !target.IsValid() || (sparePlayers && target.GetComponent<PlayerController>().IsValid()) ) continue;
			var bounds = target.GetComponent<Collider>()?.GetWorldBounds() ?? new BBox( target.WorldPosition, target.WorldPosition );
			var nearest = bounds.ClosestPoint( origin );
			float amount = (Incinerator ? 5 : 10) * (1 - nearest.Distance( origin ) / Range);
			if ( amount <= 0 || Scene.Trace.Ray( origin, bounds.Center ).IgnoreGameObjectHierarchy( target.GameObject )
				.WithoutTags( "trigger", "player", "npc" ).Run().Hit ) continue;
			var hit = new DamageInfo { Attacker = attacker.IsValid() ? attacker : GameObject, Weapon = GameObject, Damage = amount, Origin = origin, Position = nearest };
			hit.Tags.Add( "explosion" );
			((IDamageable)target).OnDamage( hit );
		}
	}
}
