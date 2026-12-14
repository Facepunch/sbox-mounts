using Sandbox.Animation;

namespace Quake;

public sealed class Fiend : Monster
{
	private FrameInterpolation pose;

	public enum Activity { Stand, Run, Claws, Leap, Land, Pain }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeSince ActionTime { get; private set; }
	[Property] public Graph Claws { get; set; }
	[Property] public Graph Leap { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public string ClawSound { get; set; }
	[Property] public string LeapSound { get; set; }
	[Property] public string PainSound { get; set; }
	[Property] public LeapContact Contact { get; set; }
	protected override float GibThreshold => -80;
	private GameObject enemy;
	private int strikes;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Action is not (Activity.Stand or Activity.Run) || !Senses.IsValid() ) return;
		var target = Senses.FindBestTarget();
		if ( !target.IsValid() ) return;
		var delta = target.WorldPosition - WorldPosition;
		if ( delta.Length < 120 )
		{
			Begin( Activity.Claws );
			Movement?.MoveTo( target.WorldPosition, 35, 120, target );
		}
		else
		{
			var bounds = target.GetComponent<PlayerController>() is { } player
				? new BBox( player.WorldPosition, player.WorldPosition + Vector3.Up * player.CurrentHeight )
				: target.GetComponent<Collider>()?.GetWorldBounds();
			float distance = delta.WithZ( 0 ).Length;
			if ( !IsOnGround || bounds is not { } hull || WorldPosition.z > hull.Maxs.z - hull.Size.z * 0.25f
				|| WorldPosition.z + 88 < hull.Mins.z + hull.Size.z * 0.25f || distance < 100
				|| (distance > 200 && Game.Random.Float() < 0.9f) ) return;
			Begin( Activity.Leap );
			PlayVoice( LeapSound );
		}
		enemy = target;
	}

	private void Begin( Activity activity )
	{
		Action = activity;
		ActionTime = 0;
		strikes = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			switch ( Action )
			{
				case Activity.Claws:
					while ( strikes < 2 && ActionTime >= (strikes == 0 ? 0.4f : 1f) )
					{
						strikes++;
						if ( !enemy.IsValid() || WorldPosition.DistanceSquared( enemy.WorldPosition ) > 100 * 100 ) continue;
						if ( !CanDamage( enemy ) ) continue;
						PlayVoice( ClawSound );
						Hit( enemy, Game.Random.Float( 10, 15 ) );
					}
					if ( ActionTime >= 1.5f ) Begin( Activity.Stand );
					break;
				case Activity.Leap:
					if ( strikes == 0 && ActionTime >= 0.3f )
					{
						strikes++;
						var forward = enemy.IsValid() ? (enemy.WorldPosition - WorldPosition).WithZ( 0 ).Normal : WorldRotation.Forward;
						if ( Contact.IsValid() ) Contact.InFlight = true;
						Launch( forward * 600 + Vector3.Up * 250 );
					}
					else if ( strikes != 0 && IsOnGround )
					{
						if ( Contact.IsValid() ) Contact.InFlight = false;
						Begin( Activity.Land );
					}
					break;
				case Activity.Land:
				case Activity.Pain:
					if ( ActionTime >= (Action == Activity.Land ? 0.2f : 0.6f) ) Begin( Activity.Stand );
					break;
				default:
					Action = IsTravelling ? Activity.Run : Activity.Stand;
					break;
			}
		}
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Claws => Claws, Activity.Leap or Activity.Land => Leap, Activity.Pain => Pain, Activity.Run => TravelGraph, _ => Idle };
		pose.SetGraph( Renderer, graph );
		if ( Action is Activity.Land or Activity.Leap )
		{
			var frame = (int)(ActionTime * 10);
			pose.Show( Renderer, Action == Activity.Land ? 10 + System.Math.Clamp( frame, 0, 1 ) : System.Math.Clamp( frame, 0, 9 ) );
		}
	}

	protected override void OnPain( float damage )
	{
		if ( NextPain > 0 || Contact is { InFlight: true } ) return;
		NextPain = 1;
		PlayVoice( PainSound );
		if ( Game.Random.Float( 0, 200 ) <= damage ) Begin( Activity.Pain );
	}
}

public sealed class FiendClaws : MonsterAttack { }
