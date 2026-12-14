using Sandbox.Animation;

namespace Quake;

public class Dog : Monster
{
	public enum Activity { Stand, Run, Bite, Leap, Pain, LongPain }
	[Sync( SyncFlags.FromHost )] public Activity Action { get; private set; }
	[Property] public Graph Bite { get; set; }
	[Property] public Graph Leap { get; set; }
	[Property] public Graph Pain { get; set; }
	[Property] public Graph LongPain { get; set; }
	[Property] public string PainSound { get; set; }
	[Property] public string BiteSound { get; set; }
	protected override float GibThreshold => -35;

	private TimeUntil finish, strike;
	private GameObject enemy;
	[Property] public LeapContact Contact { get; set; }
	private bool Leaping => Contact.IsValid() && Contact.InFlight;

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || finish > 0 || Leaping || !Senses.IsValid() ) return;
		var target = Senses.FindBestTarget();
		if ( !target.IsValid() ) return;
		var player = target.GetComponent<PlayerController>();
		var targetEye = player?.EyePosition ?? target.GetComponent<Sandbox.Npcs.BaseNpc>()?.EyePosition
			?? target.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
		bool jump = EyePosition.DistanceSquared( targetEye ) >= 120 * 120;
		if ( jump )
		{
			var distance = (target.WorldPosition - WorldPosition).WithZ( 0 ).Length;
			var bounds = player.IsValid()
				? new BBox( player.WorldPosition, player.WorldPosition + Vector3.Up * player.CurrentHeight )
				: target.GetComponent<Collider>()?.GetWorldBounds();
			if ( distance is < 80 or > 150 || !IsOnGround || bounds is not { } hull
				|| WorldPosition.z > hull.Maxs.z - hull.Size.z * 0.25f
				|| WorldPosition.z + 64 < hull.Mins.z + hull.Size.z * 0.25f ) return;
		}
		else Movement?.MoveTo( target.WorldPosition, 35, 100, target );
		enemy = target;
		Action = jump ? Activity.Leap : Activity.Bite;
		strike = jump ? 0.1f : 0.3f;
		finish = jump ? 0.9f : 0.8f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Health > 0 )
		{
			if ( enemy.IsValid() && strike <= 0 )
			{
				var delta = enemy.WorldPosition - WorldPosition;
				if ( Action == Activity.Leap )
				{
					if ( Contact.IsValid() ) Contact.InFlight = true;
					Launch( delta.WithZ( 0 ).Normal * 300 + Vector3.Up * 200 );
				}
				else
				{
					PlayVoice( BiteSound );
					if ( delta.Length <= 100 && CanDamage( enemy ) )
						Hit( enemy, 8 * (Game.Random.Float() + Game.Random.Float() + Game.Random.Float()) );
				}
				enemy = null;
			}
			if ( finish <= 0 && (!Leaping || IsOnGround) )
			{
				if ( Contact.IsValid() ) Contact.InFlight = false;
				Action = IsTravelling ? Activity.Run : Activity.Stand;
			}
		}
		if ( !Renderer.IsValid() ) return;
		var graph = Action switch { Activity.Run => TravelGraph, Activity.Bite => Bite, Activity.Leap => Leap,
			Activity.Pain => Pain, Activity.LongPain => LongPain, _ => Idle };
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
	}

	protected override void OnPain( float damage )
	{
		enemy = null;
		Action = Game.Random.Float() < 0.5f ? Activity.Pain : Activity.LongPain;
		finish = Action == Activity.Pain ? 0.6f : 1.6f;
		PlayVoice( PainSound );
	}
}

public sealed class DogJaws : MonsterAttack { }
