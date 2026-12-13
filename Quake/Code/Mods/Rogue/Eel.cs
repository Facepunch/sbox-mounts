namespace Quake.Mods.Rogue;

public sealed class Eel : Monster
{
	[Property] public string PainSound { get; set; }
	[Property] public string ChargeSound { get; set; }
	[Sync( SyncFlags.FromHost )] private int Skin { get; set; }
	protected override float GibThreshold => -12;
	[Sync( SyncFlags.FromHost )] private TimeUntil PainEnds { get; set; }
	private GameObject prey;
	private TimeSince attackTime;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || PainEnds > 0 || prey.IsValid() || !Senses.IsValid() ) return;
		prey = Senses.FindBestTarget();
		attackTime = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost )
		{
			if ( !prey.IsValid() || Health <= 0 ) Skin = 0;
			else if ( attackTime >= 1.1f )
			{
				var origin = WorldPosition + Vector3.Up * 24;
				var end = prey.GetComponent<Collider>()?.GetWorldBounds().Center ?? prey.WorldPosition;
				if ( Wet( end ) && Clear( origin, end, prey ) ) Discharge( origin );
				prey = null;
				Skin = 0;
			}
			else if ( attackTime >= 0.7f )
			{
				if ( Skin == 0 ) PlayVoice( ChargeSound );
				Skin = System.Math.Clamp( (int)(attackTime * 10) - 6, 1, 4 );
			}
		}
		if ( !Renderer.IsValid() ) return;
		if ( Renderer.MaterialGroup != Skins[Skin] ) Renderer.MaterialGroup = Skins[Skin];
		var graph = PainEnds > 0 ? Death : Idle;
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
		if ( PainEnds > 0 )
			Renderer.Animation.Parameters.TrySet( "frame", FlinchFrame( (0.7f - (float)PainEnds) * 10 ) );
	}

	// The first four death poses also form the forward-and-back flinch.
	internal static float FlinchFrame( float frame ) => 3 - System.MathF.Abs( 3 - System.Math.Clamp( frame, 0, 6 ) );

	protected override void ConfigureCorpse( GameObject corpse )
	{
		corpse.AddComponent<EelDeath>().Age = 0;
	}

	private static readonly string[] Skins = ["Skin 0", "Skin 1", "Skin 2", "Skin 3", "Skin 4"];

	private bool Wet( Vector3 point ) =>
		Scene.GetAll<LiquidMap>().Any( map => map.Active && map.Sample( point ) != LiquidMap.Liquid.Dry )
		|| Scene.GetAll<WaterBody>().Any( water => water.Active && water.Contains( point ) );

	private bool Clear( Vector3 origin, Vector3 end, GameObject target ) =>
		!Scene.Trace.Ray( origin, end ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( target )
			.WithoutTags( "trigger" ).Run().Hit;

	private void Discharge( Vector3 origin )
	{
		var targets = Scene.FindInPhysics( new Sphere( origin, 85 ) )
			.Select( obj => obj.GetComponentInParent<IDamageable>() ).OfType<Component>().Distinct().ToArray();
		foreach ( var target in targets )
		{
			if ( !target.IsValid() || target is Eel ) continue;
			var center = target.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
			float distance = center.Distance( origin );
			if ( distance > 85 || !Wet( center ) || !Clear( origin, center, target.GameObject ) ) continue;
			((IDamageable)target).OnDamage( new DamageInfo( 45 - distance * 0.5f, GameObject, GameObject )
				{ Origin = origin, Position = center, Tags = ["shock"] } );
		}
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 ) return;
		NextPain = 1;
		PainEnds = 0.7f;
		prey = null;
		Skin = 0;
		PlayVoice( PainSound );
	}
}

public sealed class EelDischarge : MonsterAttack { }

[Hide]
public sealed class EelDeath : Component
{
	[Sync( SyncFlags.FromHost )] public TimeSince Age { get; set; }
	private SkinnedModelRenderer renderer;
	private bool settled;

	protected override void OnStart() => renderer = GetComponent<SkinnedModelRenderer>();

	protected override void OnUpdate()
	{
		if ( settled || !renderer.IsValid() ) return;
		float tick = Age * 10;
		float frame = tick < 6 ? Eel.FlinchFrame( tick ) : System.Math.Clamp( tick - 6, 0, 9 );
		renderer.Animation.Parameters.TrySet( "frame", frame );
		if ( tick >= 15 ) settled = true;
	}
}
