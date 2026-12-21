namespace Quake.Mods.MachineGames;

[Hide]
public sealed class MultiTouch : Component, Component.ITriggerListener
{
	[Property] public Doo Targets { get; set; }
	[Property] public bool OnEntry { get; set; } = true;
	[Property] public bool OnExit { get; set; } = true;
	[Property] public bool GroundedOnly { get; set; }

	private Collider field;
	private GameObject user;
	private TimeUntil release;
	private bool active;

	void ITriggerListener.OnTriggerEnter( Collider self, Collider other )
	{
		if ( !Networking.IsHost ) return;
		field = self;
		Touch( other );
	}

	protected override void OnFixedUpdate()
	{
		if ( !field.IsValid() || !Networking.IsHost ) return;
		foreach ( var other in field.Touching )
			if ( Touch( other ) ) return;
		if ( active && release <= 0 )
		{
			active = false;
			if ( OnExit ) RunDoo( Targets, c => c.SetArgument( "user", user.IsValid() ? user : GameObject ) );
			user = null;
		}
		if ( !active && !field.Touching.Any() ) field = null;
	}

	private bool Touch( Collider other )
	{
		if ( !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player
			|| (GroundedOnly && !player.IsOnGround) || DamageRules.IsDead( player ) ) return false;
		user = player.GameObject;
		release = 0.2f;
		if ( active ) return true;
		active = true;
		if ( OnEntry ) RunDoo( Targets, c => c.SetArgument( "user", user ) );
		return true;
	}
}
