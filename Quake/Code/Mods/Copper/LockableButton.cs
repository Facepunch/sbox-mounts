namespace Quake.Mods.Copper;

[Hide]
public sealed class LockableButton : Component, Component.IDamageable, Component.ITriggerListener
{
	[Property] public Vector3 Rest { get; set; }
	[Property] public Vector3 Pressed { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public float HealthThreshold { get; set; }
	[Property] public BoxCollider Field { get; set; }
	[Property] public SwitchableWall Frame { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public string Message { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public Component Map { get; set; }
	[Property] public Doo Output { get; set; }

	private enum Motion { Resting, Pressing, Held, Returning }
	private Motion motion;
	internal int State => motion switch { Motion.Held => 0, Motion.Resting => 1, Motion.Pressing => 2, _ => 3 };
	private bool locked, occupied;
	private float damage;
	private Vector3 start, destination;
	private float duration;
	private TimeSince elapsed;
	private GameObject activator;
	private readonly List<Collider> touching = [];

	public void SetLocked( bool value )
	{
		if ( !Networking.IsHost ) return;
		locked = value;
		if ( !value ) damage = 0;
		Move( value );
	}

	public void Activate( GameObject user )
	{
		if ( Networking.IsHost && !locked && motion == Motion.Resting ) Press( user );
	}

	private void Press( GameObject user )
	{
		activator = user;
		if ( Sound is not null ) MapAudio.Play( Sound, WorldPosition );
		Move( true );
	}

	private void Move( bool press )
	{
		motion = press ? Motion.Pressing : Motion.Returning;
		start = LocalPosition;
		destination = press ? Pressed : Rest;
		duration = (destination - start).Length / Speed;
		elapsed = 0;
		if ( !press && Frame.IsValid() ) Frame.SetNormal();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( occupied && !locked && motion is Motion.Resting or Motion.Returning )
		{
			Field.GetTouching( touching );
			occupied = touching.Count > 0;
			foreach ( var other in touching )
				if ( Touch( other ) ) break;
			touching.Clear();
		}
		if ( motion == Motion.Resting ) return;
		if ( motion == Motion.Held )
		{
			if ( !locked && Wait >= 0 && elapsed >= Wait ) Move( false );
			return;
		}
		if ( elapsed < System.MathF.Max( 0.1f, duration ) )
		{
			if ( duration >= 0.1f ) LocalPosition = start + (destination - start) * (elapsed / duration);
			return;
		}
		LocalPosition = destination;
		if ( motion == Motion.Returning ) { motion = Motion.Resting; return; }
		motion = Motion.Held;
		elapsed = 0;
		if ( Frame.IsValid() ) Frame.SetAlternate();
		if ( !locked ) _ = Fire( activator );
	}

	private async Task Fire( GameObject user )
	{
		var map = Map;
		var output = Output;
		var message = Message;
		if ( Delay > 0 ) await GameTask.DelaySeconds( Delay );
		if ( !map.IsValid() ) return;
		if ( !user.IsValid() ) user = null;
		MapSecrets.ShowMessage( message, user?.Network.Owner );
		if ( output is not null ) map.RunDoo( output, c => c.SetArgument( "user", user ) );
	}

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		if ( !Networking.IsHost || self != Field ) return;
		occupied = true;
		Touch( other );
	}

	private bool Touch( Collider other )
	{
		if ( locked || motion is Motion.Pressing or Motion.Held || !other.IsValid() ) return false;
		if ( other.GetComponentInParent<PlayerController>() is not { } player ) return false;
		if ( DamageRules.IsDead( player ) ) return false;
		Press( player.GameObject );
		return true;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || locked || HealthThreshold <= 0 || hit.Damage <= 0 || motion is Motion.Pressing or Motion.Held ) return;
		damage += DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( damage < HealthThreshold ) return;
		damage = 0;
		Press( hit.Attacker );
	}
}
