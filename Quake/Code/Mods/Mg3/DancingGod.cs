using Sandbox.Animation;

namespace Quake.Mods.Mg3;

[Hide]
public sealed partial class DancingGod : Component, Component.IDamageable
{
	[Property] public SkinnedModelRenderer Body { get; set; }
	[Property] public Graph Idle { get; set; }
	[Property] public Graph Thrash { get; set; }
	[Property] public Model Diamond { get; set; }
	[Property] public string ShotSound { get; set; }
	[Property] public string PainSound { get; set; }
	[Property] public string DeathSound { get; set; }
	[Property] public LevelTransition Level { get; set; }
	[Property] public string StartMap { get; set; }
	[Property] public string Ending { get; set; }
	[Property] public Doo Wave1 { get; set; }
	[Property] public Doo Wave2 { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 12000;
	public float MaxHealth => 12000;
	[Sync( SyncFlags.FromHost )] private bool Reacting { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince Age { get; set; }
	private int phase;
	private GameObject enemy;
	private int attack, attackFrame;
	private TimeUntil nextShot;
	private TimeUntil? diamondDelay;
	private Vector3 diamondOrigin;

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || !user.IsValid() || user.GetComponentInParent<PlayerController>() is not { } player ) return;
		if ( !enemy.IsValid() ) RestartAttack();
		enemy = player.GameObject;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Health <= 0 || Reacting || hit.Damage <= 0 ) return;
		Activate( hit.Attacker );
		Health -= DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( Health > 0 && (phase >= 4 || Health >= MaxHealth * (1 - phase * .25f)) ) return;
		Reacting = true;
		Age = 0;
		var sound = Health > 0 ? PainSound : DeathSound;
		if ( sound is not null ) MapAudio.Play( sound, WorldPosition );
		if ( Health <= 0 ) return;
		var wave = ++phase switch { 2 => Wave1, 3 or 4 => Wave2, _ => null };
		if ( wave is not null ) this.RunDoo( wave, c => c.SetArgument( "user", GameObject ) );
	}

	private void RestartAttack()
	{
		secondSummon = false;
		nextSummon = 2.2f;
		attackFrame = 0;
		nextShot = 1.4f;
	}

	private void FireDiamonds()
	{
		if ( !enemy.IsValid() || Diamond is not { IsError: false } ) return;
		var aim = (enemy.WorldPosition - diamondOrigin).WithZ( 0 );
		if ( aim.IsNearlyZero() ) return;
		if ( ShotSound is not null ) MapAudio.Play( ShotSound, diamondOrigin );
		var facing = Rotation.LookAt( aim );
		for ( int row = 0; row < 2; row++ )
		{
			var origin = diamondOrigin + Vector3.Up * (row * 16 - 8);
			for ( int i = -8; i <= 7; i++ )
			{
				int yaw = 8 * i + 4 * row;
				int offset = System.Math.Abs( yaw );
				if ( offset >= 60 || System.MathF.Abs( offset - 22.5f ) < 9.94f ) continue;
				var rotation = facing * Rotation.FromYaw( yaw );
				Nail.Launch( GameObject, GameObject, Diamond, new Transform( origin + rotation.Forward * 64, rotation ), 18, 400, immuneTag: "quake_boss_eye" );
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( !Body.IsValid() ) return;
		if ( !Reacting )
		{
			if ( Body.Animation.Graph != Idle ) Body.Animation.Graph = Idle;
			if ( Networking.IsHost && enemy.IsValid() )
			{
				if ( nextSummon <= 0 )
				{
					SummonZombie();
					nextSummon = secondSummon ? 2.4f : 2.2f;
					secondSummon = !secondSummon;
				}
				var direction = (enemy.WorldPosition - WorldPosition).WithZ( 0 );
				if ( !direction.IsNearlyZero() )
				{
					if ( nextShot <= 0 )
					{
						if ( attack++ % 3 != 0 || phase == 0 )
						{
							diamondOrigin = WorldPosition;
							diamondDelay = (TimeUntil)0.1f;
						}
						else SpecialAttack();
						attackFrame = (attackFrame + 1) % 3;
						nextShot = attackFrame == 0 ? 1.6f : 1.5f;
					}
					var target = Rotation.LookAt( direction );
					WorldRotation = Rotation.Slerp( WorldRotation, target, System.MathF.Min( 1, 100 * Time.Delta / System.MathF.Max( 0.01f, WorldRotation.Distance( target ) ) ) );
				}
			}
			return;
		}
		if ( Body.Animation.Graph != Thrash ) Body.Animation.Graph = Thrash;
		int tick = (int)(Age * 10);
		int frame = Health > 0 ? System.Math.Min( tick, 14 ) : tick < 45 ? tick % 15 : System.Math.Min( tick - 30, 19 );
		Body.Animation.Parameters.TrySet( "frame", (float)frame );
		if ( !Networking.IsHost ) return;
		if ( Health > 0 && tick >= 15 )
		{
			Reacting = false;
			RestartAttack();
		}
		if ( Health <= 0 && tick >= 49 )
		{
			if ( Level.IsValid() )
			{
				Level.MonsterKilled();
				Level.Begin( StartMap, false, ending: Ending );
			}
			GameObject.Destroy();
		}
	}
}
