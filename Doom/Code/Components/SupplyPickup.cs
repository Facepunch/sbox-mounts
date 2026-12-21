namespace Doom;

public sealed class SupplyPickup : Component, Component.ITriggerListener
{
	[Property] public int ThingId { get; set; }
	[Property] public int Amount { get; set; } = 1;
	[Property] public int Limit { get; set; } = 200;
	[Property] public SoundEvent PickupSound { get; set; }

	[Property] public string FistPrefab { get; set; }

	[Property] public string GradingPath { get; set; }

	internal static bool HandlesPowerup( int id ) => id is 2022 or 2023 or 2024 or 2025 or 2026 or 2045;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !other.IsValid() ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() ) return;
		var vitals = player.Components.GetAll<IDamageable>().FirstOrDefault( x => x.MaxHealth > 0 );
		if ( vitals is not { Health: > 0 } ) return;

		switch ( ThingId )
		{
			case 2022:
				TimedPowerup.Give<Invulnerability>( player, 30 ).GradingPath = GradingPath;
				break;
			case 2023:
				vitals.Health = System.Math.Max( 100, vitals.Health );
				player.GameObject.GetOrAddComponent<Berserk>();
				if ( player.GetComponentInChildren<BaseInventoryComponent>() is { } inventory )
				{
					var fist = inventory.GetComponentsInChildren<StarterWeapon>( true ).FirstOrDefault( w => w.ThingId == StarterWeapon.Fist );
					if ( !fist.IsValid() && FistPrefab is not null ) fist = inventory.Pickup( FistPrefab ) as StarterWeapon;
					if ( fist.IsValid() ) inventory.Switch( fist );
				}
				break;
			case 2024:
				TimedPowerup.Give<PartialInvisibility>( player, 60 );
				break;
			case 2025:
				TimedPowerup.Give<RadiationSuit>( player, 60 );
				break;
			case 2026:
				if ( player.GetComponent<ComputerAreaMap>().IsValid() ) return;
				var map = player.AddComponent<ComputerAreaMap>();
				if ( player.Network.Active ) player.Network.Refresh( map );
				break;
			case 2045:
				TimedPowerup.Give<LightAmplification>( player, 120 );
				break;
			case 2011 or 2012 when vitals.Health < vitals.MaxHealth:
				vitals.Health = System.Math.Min( vitals.MaxHealth, vitals.Health + (ThingId == 2011 ? 10 : 25) );
				break;
			case 2014 or 2013:
				if ( vitals.Health < Limit ) vitals.Health = System.Math.Min( Limit, vitals.Health + Amount );
				break;
			case 83:
				vitals.Health = System.Math.Max( Amount, vitals.Health );
				vitals.Armour = System.Math.Max( 200, vitals.Armour );
				break;
			case 2015:
				if ( vitals.Armour < Limit ) vitals.Armour = System.Math.Min( Limit, vitals.Armour + Amount );
				break;
			case 2018 when vitals.Armour < 100:
				vitals.Armour = 100;
				break;
			case 2019 when vitals.Armour < 200:
				vitals.Armour = 200;
				break;
			default:
				return;
		}

		if ( PickupSound is not null ) MapAudio.Play( PickupSound, WorldPosition, player );
		GameObject.Destroy();
	}
}

public sealed class RadiationSuit : TimedPowerup { }

public sealed class Berserk : Component { }
