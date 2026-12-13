namespace Quake;

[Hide]
public sealed partial class MapTrigger : Component, Component.ITriggerListener, Component.IDamageable
{
	[Property] public bool FireOnStart { get; set; }
	[Property] public Doo OnTriggered { get; set; }
	[Property] public int Count { get; set; } = 1;
	[Property] public float ResetAfter { get; set; }
	[Property] public bool AnnounceCount { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public float ShootHealth { get; set; }
	[Property] public MapSecrets Secrets { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string Sound { get; set; }

	[Property] public bool Locked { get; set; }
	[Property] public bool AwaitingUse { get; set; }

	private float damage;
	private TimeUntil next;
	private TimeUntil reset;
	private int initialCount;
	private bool spent;

	protected override void OnStart()
	{
		if ( FireOnStart && Networking.IsHost ) Activate( GameObject );
	}

	public void TurnOn()
	{
		if ( !Networking.IsHost ) return;
		AwaitingUse = Locked = false;
	}

	public void Use( GameObject user )
	{
		if ( !Networking.IsHost ) return;
		if ( AwaitingUse && CopperTouch )
		{
			AwaitingUse = false;
			if ( ArmField.IsValid() )
			{
				ArmField.Enabled = true;
				if ( Network.Active ) Network.Refresh( ArmField );
			}
		}
		else if ( AwaitingUse ) TurnOn();
		else Activate( user );
	}
	public void TurnOff() { if ( Networking.IsHost ) Locked = true; }

	public void ResetRelay()
	{
		if ( !Networking.IsHost ) return;
		spent = Locked = false;
		next = 0;
	}

	public void Activate( GameObject user = null ) => Fire( user );

	private void Fire( GameObject user, bool sharedTouch = false )
	{
		if ( !Networking.IsHost || Locked || AwaitingUse || spent || (next > 0 && !sharedTouch) || Count <= 0 ) return;
		if ( Secrets.IsValid() && (!user.IsValid() || !user.GetComponent<PlayerController>().IsValid()) ) return;
		if ( ResetAfter > 0 )
		{
			if ( initialCount == 0 ) initialCount = Count;
			if ( reset <= 0 ) Count = initialCount;
			reset = ResetAfter;
		}
		Count--;
		if ( AnnounceCount && user.IsValid() && user.GetComponent<PlayerController>().IsValid() )
		{
			var progress = Count switch
			{
				0 => "Sequence completed!",
				< 4 => $"Only {Count} more to go...",
				_ => "There are more to go..."
			};
			MapSecrets.ShowMessage( progress, user.Network.Owner );
		}
		if ( Count > 0 ) return;
		spent = Wait < 0;
		if ( spent && ShootHealth > 0 && GetComponent<Collider>() is { } collider )
		{
			collider.Enabled = false;
			if ( Network.Active ) Network.Refresh( collider );
		}
		next = Wait;
		damage = 0;
		Count = 1;
		if ( Sound is not null ) MapAudio.Play( Sound, WorldPosition );
		if ( Secrets.IsValid() ) Secrets.Discover();
		MapSecrets.ShowMessage( Message, user.IsValid() ? user.Network.Owner : null );
		RunDoo( OnTriggered, c => c.SetArgument( "user", user ) );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Locked || AwaitingUse || ShootHealth <= 0 || spent || next > 0 ) return;
		damage += DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( damage >= ShootHealth ) Activate( hit.Attacker );
	}
}
