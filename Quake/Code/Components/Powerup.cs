namespace Quake;

[Hide]
public abstract class Powerup : Component
{
	[Sync( SyncFlags.FromHost )] public TimeUntil Expires { get; private set; }
	internal bool Effective => Expires > 0;
	private string warning;
	protected string EffectSound { get; private set; }
	private bool warned;
	private TimeUntil nextWarning;

	protected virtual float Duration => 30;
	protected virtual string WarningMessage => null;

	protected override void OnStart()
	{
		if ( Networking.IsHost && Network.Active ) Network.Refresh( this );
	}

	internal void Remove()
	{
		var owner = GameObject;
		Destroy();
		if ( owner.Network.Active ) owner.Network.Refresh( this );
	}

	internal static void Grant( PlayerController player, Artifact kind, string warningSound, string hitSound, string eyesPath, string shieldPath = null )
	{
		var item = ArtifactItem.ByKind.GetValueOrDefault( kind ) ?? ArtifactItem.ByKind[Artifact.Biosuit];
		var effect = item.EquipEffect( player );
		effect.Expires = effect.Duration;
		effect.warning = warningSound;
		effect.warned = false;
		effect.nextWarning = 0;
		effect.EffectSound = hitSound;
		if ( effect is RingOfShadows ring ) ring.EyesPath = eyesPath;
		if ( effect is Mods.Rogue.PowerShield shield ) shield.ModelPath = shieldPath;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( Expires <= 0 ) Remove();
		else if ( Expires <= 3 && nextWarning <= 0 && (!warned || WarningMessage is not null) )
		{
			if ( !warned && warning is not null ) MapAudio.Play( warning, WorldPosition );
			if ( WarningMessage is not null && GetComponent<PlayerController>() is { } player )
				PickupFeedback.Show( player, warned ? null : WarningMessage );
			warned = true;
			nextWarning = 1;
		}
	}
}

[Hide]
public sealed class Biosuit : Powerup
{
	protected override string WarningMessage => "Air supply in Biosuit expiring";
}

[Hide]
public sealed class QuadDamage : Powerup, BaseCombatWeapon.IEvents
{
	protected override string WarningMessage => "Quad Damage is wearing off";
	private TimeUntil nextSound;

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !Networking.IsHost || name != WeaponEvents.Attack || !Effective || nextSound > 0 || EffectSound is null ) return;
		nextSound = 1;
		MapAudio.Play( EffectSound, WorldPosition );
	}
}

[Hide]
public sealed class Pentagram : Powerup
{
	protected override string WarningMessage => "Protection is almost burned out";
	private TimeUntil nextSound;

	internal void Block( IDamageable.DamageEvent hit )
	{
		hit.Cancelled = true;
		if ( EffectSound is null || nextSound > 0 ) return;
		MapAudio.Play( EffectSound, WorldPosition );
		nextSound = 2;
	}
}

public enum Artifact { Biosuit, QuadDamage, Pentagram, Ring, EmpathyShield, Wetsuit, PowerShield, AntiGravBelt, LavaSuit }

public sealed class PowerupPickup : BaseInventoryItem
{
	[Property] public Artifact Kind { get; set; }
	[Property] public string HitSound { get; set; }
	[Property] public string ShieldPath { get; set; }
	[Property] public string EyesPath { get; set; }
	[Property] public string PickupSound { get; set; }
	[Property] public string WarningSound { get; set; }
	[Property] public Doo OnPickup { get; set; }

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) => TouchSupply.LivingPlayer( inventory ).IsValid();

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !Networking.IsHost || TouchSupply.LivingPlayer( inventory ) is not { } player ) return false;
		Powerup.Grant( player, Kind, WarningSound, HitSound, EyesPath, ShieldPath );
		GetComponent<SupplyOrigin>()?.Collected( inventory );
		if ( PickupSound is not null ) MapAudio.Play( PickupSound, player.WorldPosition );
		if ( Kind is Artifact.Biosuit or Artifact.QuadDamage or Artifact.Pentagram or Artifact.Ring )
			PickupFeedback.Show( player, $"You got the {DisplayName}" );
		inventory.RunDoo( OnPickup, c => c.SetArgument( "user", player.GameObject ) );
		GameObject.Destroy();
		return false;
	}
}
