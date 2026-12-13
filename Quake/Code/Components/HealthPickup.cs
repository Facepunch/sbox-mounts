namespace Quake;

public sealed class HealthPickup : BaseInventoryItem
{
	[Property] public int Amount { get; set; }
	[Property] public string SoundPath { get; set; }
	[Property] public Doo OnPickup { get; set; }

	private IDamageable Recipient( BaseInventoryComponent inventory ) =>
		inventory.GetComponentsInParent<IDamageable>().FirstOrDefault( x => x.MaxHealth > 0 );

	private float Limit( IDamageable target ) => Amount == 100 ? 250 : System.Math.Min( 250, DamageRules.HealthLimit( target ) );

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		Recipient( inventory ) is { Health: > 0 } target && target.Health < Limit( target );

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Recipient( inventory ) is not { Health: > 0 } target || target.Health >= Limit( target ) ) return false;
		var previous = target.Health;
		target.Health = System.Math.Min( previous + Amount, Limit( target ) );
		if ( target.Health <= previous ) return false;
		if ( Amount == 100 && target.Health > DamageRules.HealthLimit( target ) && target is Component owner )
			owner.GameObject.AddComponent<MegahealthDecay>().Target = owner;
		GetComponent<SupplyOrigin>()?.Collected( inventory );
		if ( inventory.GetComponentInParent<PlayerController>() is { } player )
			PickupFeedback.Show( player, $"You receive {Amount} health" );
		if ( SoundPath is not null ) MapAudio.Play( SoundPath, inventory.WorldPosition );
		inventory.RunDoo( OnPickup, c => c.SetArgument( "user", inventory.GameObject ) );
		GameObject.Destroy();
		return false;
	}
}

[Hide]
public sealed class MegahealthDecay : Component
{
	internal Component Target { get; set; }
	private TimeUntil next = 5f;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || next > 0 ) return;
		if ( !Target.IsValid() || Target is not IDamageable health || health.Health <= DamageRules.HealthLimit( health ) )
		{
			Destroy();
			return;
		}
		health.Health -= 1;
		next = 1f;
	}
}
