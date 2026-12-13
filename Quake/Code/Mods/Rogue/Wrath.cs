using Sandbox.Animation;

namespace Quake.Mods.Rogue;

public class Wrath : Monster
{
	[Property] public Graph[] Casts { get; set; }
	[Property] public Graph[] Pains { get; set; }
	[Property] public string CastSound { get; set; }
	[Property] public string PainSound { get; set; }
	[Property] public string ImpactSound { get; set; }
	[Property] public string Explosion { get; set; }
	[Property] public Color32[] BurstColors { get; set; }
	[Property] public Model Ball { get; set; }
	[Sync( SyncFlags.FromHost )] protected Graph Action { get; set; }
	protected override float GibThreshold => float.NegativeInfinity;
	private TimeUntil release, finish, cooldown;
	private GameObject target;
	private int cast;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || finish > 0 || cooldown > 0 || !Senses.IsValid() ) return;
		target = Senses.FindBestTarget();
		if ( !target.IsValid() ) return;
		var roll = Game.Random.Float();
		cast = roll < 0.25f ? 0 : roll < 0.65f ? 1 : 2;
		Action = Casts[cast];
		release = cast switch { 0 => 1f, 1 => 0.5f, _ => 0.6f };
		finish = cast switch { 0 => 1.4f, 1 => 1.3f, _ => 1.5f };
		PlayVoice( CastSound );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Health <= 0 || !Renderer.IsValid() ) return;
		if ( Networking.IsHost ) UpdateAction();
		var graph = Action ?? (IsTravelling ? TravelGraph : Idle);
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
	}

	protected virtual void UpdateAction()
	{
		if ( target.IsValid() && release <= 0 )
		{
			var source = Renderer.WorldPosition;
			var offset = cast switch { 0 => new Vector3( 20, 0, 12 ), 1 => new Vector3( 18, 0, 10 ), _ => new Vector3( 12, -20, 12 ) };
			WrathBall.Launch( this, target, source + WorldRotation * offset, (target.WorldPosition + Vector3.Up * 34 - source).Normal );
			cooldown = 2;
			target = null;
		}
		if ( finish <= 0 ) Action = null;
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 ) return;
		float roll = Game.Random.Float();
		NextPain = roll > 0.1f ? 0.5f : 3;
		if ( roll > 0.1f ) return;
		target = null;
		Action = Pains[roll < 0.07f ? 0 : 1];
		finish = roll < 0.07f ? 0.6f : 1.1f;
		PlayVoice( PainSound );
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		var burst = corpse.AddComponent<WrathDeath>();
		burst.Gibs = Gibs;
		burst.Age = 0;
		burst.Colors = BurstColors;
	}
}

public sealed class WrathCast : MonsterAttack { }

[Hide]
public sealed class WrathDeath : Component
{
	[Property] public string[] FleshGibs { get; set; }
	private int bursts;
	[Property] public string[] Gibs { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Sync( SyncFlags.FromHost )] public TimeSince Age { get; set; }
	private SkinnedModelRenderer visual;
	protected override void OnStart() => visual = GetComponent<SkinnedModelRenderer>();

	protected override void OnUpdate()
	{
		int tick = (int)(Age * 10);
		bool overlord = FleshGibs is { Length: > 0 };
		int frame = overlord ? (int)(Age * 20) + 1 : tick < 4 ? tick + 1 : tick * 2 - 2;
		if ( overlord && frame >= 10 ) frame--;
		if ( visual.IsValid() )
		{
			if ( overlord && tick >= 8 ) visual.Enabled = false;
			else visual.Animation.Parameters.TrySet( "frame", (float)System.Math.Clamp( frame, 1, overlord ? 17 : 14 ) );
		}
		if ( !Networking.IsHost ) return;
		int count = overlord ? 3 : 1;
		while ( bursts < count && tick >= 8 + bursts )
		{
			if ( !overlord ) Blast.Damage( this, GameObject, WorldPosition, 80 );
			if ( bursts == 0 ) ThrowParts( Gibs, overlord );
			else
			{
				ThrowParts( FleshGibs, true );
				ThrowParts( FleshGibs, true );
			}
			PaletteBurst.Show( WorldPosition + Vector3.Up * 24, Colors );
			bursts++;
		}
		if ( bursts == count ) GameObject.Destroy();
	}

	private void ThrowParts( string[] paths, bool forward )
	{
		foreach ( var path in paths ?? [] )
		{
			if ( path is null || Model.Load( path ) is not { IsError: false } model ) continue;
			var part = Gib.Throw( model, WorldTransform, GetComponent<MonsterCorpse>().Health, NetworkMode.Object );
			if ( forward ) part.GetComponent<Rigidbody>().Velocity = WorldRotation.Forward * 250
				+ WorldRotation.Up * Game.Random.Float( 250, 350 ) + WorldRotation.Right * Game.Random.Float( -100, 100 );
			part.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Game.Random.Float( 10, 20 );
			if ( Networking.IsActive ) part.NetworkSpawn();
		}
	}

}
