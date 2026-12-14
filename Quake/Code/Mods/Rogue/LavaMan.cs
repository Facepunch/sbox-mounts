using Sandbox.Animation;

namespace Quake.Mods.Rogue;

public sealed class LavaMan : Monster
{
	[Property] public Graph Rise { get; set; }
	[Property] public Graph Cast { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public Model Ball { get; set; }
	[Property] public string Explosion { get; set; }
	[Property] public string EmergeSound { get; set; }
	[Property] public string SightSound { get; set; }
	[Property] public string ThrowSound { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Sync( SyncFlags.FromHost )] private Graph Action { get; set; }
	private TimeSince elapsed;
	private int events;
	private GameObject enemy;
	protected override float GibThreshold => float.NegativeInfinity;

	internal void SetSkill( Skill skill ) => Health = MaxHealth = 1250 + 250 * (int)skill;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		Begin( Rise );
		PlayVoice( EmergeSound );
		Splash.Lava( Renderer.WorldPosition, Colors );
	}

	private void Begin( Graph graph )
	{
		Action = graph;
		elapsed = 0;
		events = 0;
	}

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Action.IsValid() || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( enemy.IsValid() ) Begin( Cast );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Health <= 0 || !Renderer.IsValid() ) return;
		if ( Networking.IsHost )
		{
			if ( Action == Rise )
			{
				if ( events == 0 && elapsed >= 0.1f ) { events++; PlayVoice( SightSound ); }
				if ( elapsed >= 1.7f ) { Action = null; BeginWeaponAttack(); }
			}
			else if ( Action == Cast )
			{
				if ( events == 0 && elapsed >= 0.6f ) { events++; Throw( 65, 130 ); }
				if ( events == 1 && elapsed >= 1.7f ) { events++; Throw( -75, 125 ); }
				if ( elapsed >= 2.3f ) Action = null;
			}
			else if ( Action == Pain && elapsed >= 1 ) Action = null;
		}
		var graph = Action ?? (IsTravelling ? Run : Idle);
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
	}

	private void Throw( float side, float height )
	{
		if ( !enemy.IsValid() || Ball is not { IsError: false } ) return;
		var start = Renderer.WorldPosition + WorldRotation.Forward * 40 + WorldRotation.Right * side + Vector3.Up * height;
		var delta = enemy.WorldPosition + Vector3.Up * 24 - start;
		float scale = System.Math.Clamp( delta.Length / 380, 1, 1.75f );
		var go = new GameObject( false, "Lava ball" ) { WorldPosition = start };
		go.Tags.Add( "projectile" );
		go.AddComponent<TrailModelRenderer>().Model = Ball;
		var shot = go.AddComponent<LavaBall>();
		shot.Owner = GameObject;
		shot.Velocity = (delta.Normal * 600 + Vector3.Up * 200) * scale;
		shot.Explosion = Explosion;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 6;
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
		PlayVoice( ThrowSound );
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 || Game.Random.Float() >= 0.05f ) return;
		NextPain = 2;
		Begin( Pain );
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		var sink = corpse.AddComponent<LavaManDeath>();
		sink.Colors = Colors;
		sink.Sound = EmergeSound;
	}
}

public sealed class LavaThrow : MonsterAttack { }

[Hide]
public sealed class LavaManDeath : Component
{
	internal Color32[] Colors;
	internal string Sound;

	protected override async void OnStart()
	{
		if ( !Networking.IsHost ) return;
		await GameTask.DelaySeconds( 0.8f );
		if ( !this.IsValid() ) return;
		Splash.Lava( WorldPosition, Colors );
		if ( Sound is not null ) MapAudio.Play( Sound, WorldPosition );
		await GameTask.DelaySeconds( 0.1f );
		if ( this.IsValid() ) GameObject.Destroy();
	}
}
