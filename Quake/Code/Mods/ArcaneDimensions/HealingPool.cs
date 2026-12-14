namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class HealingPool : Component
{
	[Property] public Collider Field { get; set; }
	[Property] public float Capacity { get; set; }
	[Property] public float Remaining { get; set; }
	[Property] public float Amount { get; set; }
	[Property] public float Interval { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Active { get; set; }
	[Property] public string HealMessage { get; set; }
	[Property] public string EmptyMessage { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public float Volume { get; set; }
	[Property] public Doo OnFirstHeal { get; set; }
	[Property] public Doo OnEmpty { get; set; }
	private TimeUntil next;
	private bool used;

	public void TurnOn() { if ( Networking.IsHost && (Capacity < 0 || Remaining >= 1) ) Active = true; }
	public void TurnOff() { if ( Networking.IsHost ) Active = false; }
	public void Toggle() { if ( Active ) TurnOff(); else TurnOn(); }

	public void Refill()
	{
		if ( !Networking.IsHost || Capacity <= 0 ) return;
		Remaining = Capacity;
		used = false;
		TurnOn();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Active || next > 0 || !Field.IsValid() ) return;
		foreach ( var other in Field.Touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player
				|| CampaignLoadout.Vitals( player ) is not { Health: >= 1 } health ) continue;
			next = Interval;
			if ( health.Health >= health.MaxHealth ) return;
			health.Health = System.MathF.Min( health.Health + System.MathF.Ceiling( Amount ), health.MaxHealth );
			if ( Sound is not null ) MapAudio.Play( Sound, player.WorldPosition, Volume );
			if ( Capacity > 0 ) Remaining -= Amount;
			bool empty = Capacity > 0 && Remaining < 1;
			var output = empty ? OnEmpty : used ? null : OnFirstHeal;
			used = true;
			if ( empty ) TurnOff();
			MapSecrets.ShowMessage( empty ? EmptyMessage : HealMessage, player.Network.Owner );
			if ( output is not null ) this.RunDoo( output, c => c.SetArgument( "user", player.GameObject ) );
			return;
		}
	}
}
