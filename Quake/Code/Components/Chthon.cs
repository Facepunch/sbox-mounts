using Sandbox.Animation;

namespace Quake;

public sealed class Chthon : Component
{
	private FrameInterpolation pose;

	public enum Activity { Dormant, Rise, Attack, ShockA, ShockB, ShockC, Death, Finished }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Sync( SyncFlags.FromHost )] private TimeSince Elapsed { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public Graph[] Clips { get; set; }
	[Property] public Model LavaBall { get; set; }
	[Property] public Color32[] LavaColors { get; set; }
	[Property] public string RiseSound { get; set; }
	[Property] public string SightSound { get; set; }
	[Property] public string ThrowSound { get; set; }
	[Property] public string PainSound { get; set; }
	[Property] public string DeathSound { get; set; }
	[Property] public string ImpactSound { get; set; }
	[Property] public string ExplosionSprite { get; set; }
	[Property] public Skill Skill { get; set; } = Skill.Normal;
	[Property] public bool Triggered { get; set; }
	[Property] public Doo OnKilled { get; set; }
	[Property] public LevelTransition Level { get; set; }

	private PlayerController enemy;
	private int strikes, events;
	private TimeUntil nextFace;
	protected override void OnStart()
	{
		if ( Networking.IsHost && !Triggered ) Activate();
	}

	public void Activate()
	{
		if ( !Networking.IsHost || Action != Activity.Dormant ) return;
		Rise();
	}

	internal void Rise()
	{
		Set( Activity.Rise );
		Splash.Lava( WorldPosition + Vector3.Up * 24, LavaColors );
		Play( RiseSound );
	}

	internal void Shock()
	{
		if ( !Networking.IsHost || Action is Activity.Dormant or >= Activity.ShockC ) return;
		Set( Skill == Skill.Easy ? Activity.ShockC : Activity.ShockA + strikes++ );
		Play( PainSound );
	}

	internal void Set( Activity action )
	{
		Action = action;
		Elapsed = 0;
		events = 0;
		if ( GetComponent<BoxCollider>() is { } hull ) hull.Enabled = action is > Activity.Dormant and < Activity.Finished;
	}

	internal void Play( string path )
	{
		if ( path is not null ) MapAudio.Play( path, WorldPosition );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost ) Advance();
		bool visible = Action is > Activity.Dormant and < Activity.Finished;
		if ( !Renderer.IsValid() ) return;
		Renderer.Enabled = visible;
		if ( !visible ) return;
		var graph = Clips[(int)Action - 1];
		pose.SetGraph( Renderer, graph );
		int tick = (int)(Elapsed * 10);
		if ( Action == Activity.ShockB ) pose.Show( Renderer, tick % 6 );
		else if ( Action == Activity.Attack ) pose.Show( Renderer, System.Math.Min( tick, 22 ) );
	}

	private void Advance()
	{
		switch ( Action )
		{
			case Activity.Rise:
				if ( events == 0 && Elapsed >= 0.1f ) { events++; Play( SightSound ); }
				if ( Elapsed >= 1.7f ) Set( Activity.Attack );
				break;
			case Activity.Attack:
				if ( nextFace <= 0 ) FaceEnemy();
				if ( events == 0 && Elapsed >= 0.8f ) { events++; Throw( 100 ); }
				if ( events == 1 && Elapsed >= 1.9f ) { events++; Throw( -100 ); }
				if ( Elapsed >= 2.3f ) Set( Activity.Attack );
				break;
			case Activity.ShockA or Activity.ShockB when Elapsed >= 1: Set( Activity.Attack ); break;
			case Activity.ShockC when Elapsed >= 1: Set( Activity.Death ); Play( DeathSound ); break;
			case Activity.Death:
				if ( events == 0 && Elapsed >= 0.8f )
				{
					events++;
					Play( RiseSound );
					Splash.Lava( WorldPosition + Vector3.Up * 24, LavaColors );
				}
				if ( Elapsed >= 0.9f )
				{
					Set( Activity.Finished );
					if ( Level.IsValid() ) Level.MonsterKilled();
					RunDoo( OnKilled );
				}
				break;
		}
	}

	private void FaceEnemy()
	{
		nextFace = 0.1f;
		if ( !enemy.IsValid() || DamageRules.IsDead( enemy ) )
			enemy = Scene.GetAll<PlayerController>().FirstOrDefault( p => p.Active && !DamageRules.IsDead( p ) );
		if ( !enemy.IsValid() ) return;
		var offset = (enemy.WorldPosition - WorldPosition).WithZ( 0 );
		if ( offset.IsNearlyZero() ) return;
		var target = Rotation.LookAt( offset );
		WorldRotation = Rotation.Slerp( WorldRotation, target, 20 / System.MathF.Max( 20, WorldRotation.Distance( target ) ) );
	}

	private void Throw( float side )
	{
		if ( !enemy.IsValid() || !LavaBall.IsValid() ) return;
		var origin = WorldPosition + Vector3.Up * 24;
		var target = enemy.WorldPosition + Vector3.Up * 24;
		var aim = Rotation.LookAt( (target - origin).Normal );
		var start = origin + aim.Forward * 100 + aim.Right * side + Vector3.Up * 200;
		if ( Skill >= Skill.Hard && enemy.Body.IsValid() )
			target += enemy.Body.Velocity.WithZ( 0 ) * (target.Distance( start ) / 300);
		var go = new GameObject( false, "Lava ball" ) { WorldPosition = start, WorldRotation = Rotation.LookAt( target - start ) };
		go.Tags.Add( "projectile" );
		go.AddComponent<TrailModelRenderer>().Model = LavaBall;
		var ball = go.AddComponent<LauncherProjectile>();
		ball.Attacker = GameObject;
		ball.Speed = 300;
		ball.Lifetime = 6;
		ball.BlastDamage = 120;
		ball.ExplosionSound = ImpactSound;
		ball.ExplosionSprite = ExplosionSprite;
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
		Play( ThrowSound );
	}
}
