using Sandbox.Animation;

namespace Quake;

public class Spawn : Monster
{
	public enum Activity { Stand, Run, Jump, Fly }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Property] public Graph Jump { get; set; }
	[Property] public Graph Fly { get; set; }
	[Property] public string HitSound { get; set; }
	[Property] public string LandSound { get; set; }
	[Property] public string ExplosionSound { get; set; }
	[Property] public string ExplosionSprite { get; set; }
	protected override float GibThreshold => float.NegativeInfinity;
	protected GameObject Enemy { get; private set; }
	private TimeSince jumpTime;
	private bool launched;
	internal bool IsLeaping => launched && Health > 0;
	private IDamageable lastContact;
	private float speedSquared;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Action is Activity.Jump or Activity.Fly || !IsOnGround || !Senses.IsValid() ) return;
		Enemy = Senses.FindBestTarget();
		if ( Enemy.IsValid() ) WindUp();
	}

	private void WindUp()
	{
		Action = Activity.Jump;
		jumpTime = 0;
		launched = false;
	}

	private void Leap()
	{
		var forward = Enemy.IsValid() ? (Enemy.WorldPosition - WorldPosition).WithZ( 0 ).Normal : WorldRotation.Forward;
		var velocity = forward * 600 + Vector3.Up * Game.Random.Float( 200, 350 );
		speedSquared = velocity.LengthSquared;
		launched = true;
		Launch( velocity );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			if ( Action == Activity.Jump )
			{
				if ( !launched && jumpTime >= 0.4f ) Leap();
				if ( jumpTime >= 0.6f ) Action = Activity.Fly;
			}
			if ( Action == Activity.Fly )
			{
				if ( IsOnGround )
				{
					if ( Enemy.IsValid() ) WindUp();
					else { launched = false; Action = Activity.Stand; }
				}
				else if ( jumpTime >= 2.1f )
				{
					jumpTime = 0.4f;
					Leap();
				}
			}
			else if ( Action != Activity.Jump ) Action = IsTravelling ? Activity.Run : Activity.Stand;
		}
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Run => TravelGraph, Activity.Jump => Jump, Activity.Fly => Fly, _ => Idle };
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		lastContact = null;
		if ( Networking.IsHost && launched && GetComponent<Rigidbody>() is { } body )
			speedSquared = body.Velocity.LengthSquared;
	}

	internal void Touch( GameObject other )
	{
		if ( !Networking.IsHost || !launched || Health <= 0 || !other.IsValid() ) return;
		if ( other.GetComponentInParent<IDamageable>() is { } victim && victim is not Spawn )
		{
			if ( speedSquared <= 400 * 400 || victim == lastContact ) return;
			lastContact = victim;
			Hit( other, Game.Random.Float( 10, 20 ) );
			PlayVoice( HitSound );
		}
		else PlayVoice( LandSound );
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		var blast = AddExplosion( corpse );
		blast.Sound = ExplosionSound;
		blast.Sprite = ExplosionSprite;
		blast.Travel = GetComponent<Rigidbody>()?.Velocity.Normal ?? Vector3.Zero;
	}

	protected virtual SpawnExplosion AddExplosion( GameObject corpse ) => corpse.AddComponent<SpawnExplosion>();
}

public sealed class BounceAttack : MonsterAttack { }

[Hide]
public sealed class BounceContact : Component, Component.ICollisionListener
{
	[Property] public Spawn Monster { get; set; }

	void ICollisionListener.OnCollisionStart( Collision hit )
	{
		if ( Monster.IsValid() ) Monster.Touch( hit.Other.GameObject );
	}
}

[Hide]
public class SpawnExplosion : Component
{
	[Property] public string Sound { get; set; }
	[Property] public string Sprite { get; set; }
	[Property] public Vector3 Travel { get; set; }
	private TimeSince age = 0;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || age < 0.1f ) return;
		Blast.Damage( this, GameObject, WorldPosition, 120 );
		if ( Sound is not null ) MapAudio.Play( Sound, WorldPosition );
		if ( Sprite is not null ) Blast.Show( Sprite, WorldPosition - Travel * 8 );
		OnExploded();
		GameObject.Destroy();
	}

	protected virtual void OnExploded() { }
}
