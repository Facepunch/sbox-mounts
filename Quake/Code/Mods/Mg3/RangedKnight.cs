using Sandbox.Animation;

namespace Quake.Mods.Mg3;

internal sealed class RangedKnightPrefab( string game ) : MonsterPrefab( game, "progs/rknight.mdl", "Ranged Knight", 190, 33 )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var knight = go.AddComponent<RangedKnight>();
		ConfigureMonster( knight, renderer, 250, Clip( "0-8.loop" ), Clip( "29-36.loop" ) );
		knight.Walk = Clip( "9-28.loop" );
		knight.Pain = Clip( "37-41" );
		knight.Death = Clip( "42-53" );
		knight.DeathC = Clip( "54-62" );
		knight.Vertical = Clip( "79-92.frames" );
		knight.Burst = Clip( "93-105.frames" );
		knight.Fan = Clip( "155-165.frames" );
		knight.Gibs = new[] { "h_hellkn", "gib1", "gib2", "gib3" }.Select( n => Host.AssetPath( game, $"progs/{n}.mdl", "vmdl" ) ).ToArray();
		knight.GibSound = Sound( "player/udeath" );
		knight.DeathSound = Sound( "rknight/death_01" );
		knight.PainSounds = new[] { Sound( "rknight/pain_01" ), Sound( "rknight/pain_02" ), Sound( "rknight/pain_03" ) };
		knight.FireSound = Sound( "hknight/attack1" );
		if ( Host.AssetPath( game, "progs/diamond_trail.mdl", "vmdl" ) is { } spike ) knight.Spike = Model.Load( spike );
		knight.Weapon = AddAttack<KnightMagic>( go, "Magic", range: 2048, delay: 0.1f );
	}
}

public sealed class KnightMagic : MonsterAttack { }

public sealed class RangedKnight : Monster
{
	public enum Activity { Idle, Moving, Pain, Vertical, Burst, Fan }
	[Sync( SyncFlags.FromHost )] private Activity Action { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince Age { get; set; }
	[Sync( SyncFlags.FromHost )] private int ExtraShots { get; set; }
	[Property] public Graph Vertical { get; set; }
	[Property] public Graph Burst { get; set; }
	[Property] public Graph Fan { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public Model Spike { get; set; }
	[Property] public string FireSound { get; set; }
	[Property] public string[] PainSounds { get; set; }
	protected override float GibThreshold => -40;
	private GameObject enemy;
	private int fired;
	private int FirstShot => Action switch { Activity.Vertical => 7, Activity.Burst => 6, _ => 5 };
	private int ShotCount => Action switch { Activity.Vertical => 5, Activity.Burst => 6 + ExtraShots, _ => 6 };
	private int Length => Action switch { Activity.Vertical => 14, Activity.Burst => 13 + ExtraShots, _ => 11 };

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Action >= Activity.Pain || Senses.FindBestTarget() is not { } target ) return;
		var delta = target.WorldPosition - WorldPosition;
		enemy = target;
		Action = Game.Random.Float() < (delta.Length > 300 ? 0.6f : 0.2f) ? Activity.Burst
			: Game.Random.Float() > (delta.z > 100 ? 0.7f : 0.5f) ? Activity.Vertical : Activity.Fan;
		ExtraShots = Action == Activity.Burst ? System.Math.Max( 0, (int)(Game.Random.Float() * 8 + 0.5f) - 1 ) : 0;
		Age = 0;
		fired = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			if ( Action >= Activity.Vertical )
			{
				while ( enemy.IsValid() && fired < ShotCount && Age >= (FirstShot + fired) * 0.1f ) Shoot( fired++ );
				if ( Age >= Length * 0.1f ) Action = Activity.Idle;
			}
			if ( Action == Activity.Pain && Age >= 0.5f ) Action = Activity.Idle;
			if ( Action < Activity.Pain ) Action = IsTravelling ? Activity.Moving : Activity.Idle;
		}

		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Vertical => Vertical, Activity.Burst => Burst, Activity.Fan => Fan,
			Activity.Moving => TravelGraph, Activity.Pain => Pain, _ => Idle };
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
		if ( Action < Activity.Vertical ) return;
		var frame = Age * 10;
		if ( Action == Activity.Burst && frame > 11 ) frame = System.MathF.Max( 11, frame - ExtraShots );
		Renderer.Animation.Parameters.TrySet( "frame", System.MathF.Min( frame, Length - 1 ) );
	}

	private void Shoot( int shot )
	{
		var aim = (enemy.WorldPosition - WorldPosition).Normal;
		if ( aim.IsNearlyZero() ) return;
		var origin = WorldPosition + Vector3.Up * 32;
		if ( Action == Activity.Fan )
		{
			aim = Rotation.FromYaw( (shot - 2) * 6 ) * aim;
			origin += aim.WithZ( -aim.z ) * 20;
			aim.z += Game.Random.Float( -0.05f, 0.05f );
		}
		else
		{
			origin += WorldRotation.Forward * 10 + Vector3.Up * (Action == Activity.Vertical ? 10 : 14);
			float spread = System.Math.Min( shot, 5 ) * 0.05f;
			aim.y += Action == Activity.Vertical ? Game.Random.Float( -0.1f, 0.1f ) : Game.Random.Float( -spread, spread );
			aim.z += Action == Activity.Vertical ? (1.5f - shot) * 0.102f : Game.Random.Float( -spread, spread );
		}
		PlayVoice( FireSound );
		Nail.Launch( GameObject, GameObject, Spike, new Transform( origin, Rotation.LookAt( aim.Normal ) ), 9, 400 );
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 || NextPain >= -5 && Game.Random.Float( 0, 30 ) > damage ) return;
		Action = Activity.Pain;
		Age = 0;
		NextPain = 1;
		PlayVoice( Game.Random.FromArray( PainSounds ) );
	}
}
