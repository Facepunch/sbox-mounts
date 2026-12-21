using System;

namespace Source1.R5;

public enum ApexArmorTier { None = 0, Common = 1, Rare = 2, Epic = 3, Legendary = 4, Mythic = 5 }
public enum ApexHelmetTier { None = 0, Common = 1, Rare = 2, Epic = 3, Legendary = 4 }
public enum ApexConsumableKind { Syringe, MedKit, ShieldCell, ShieldBattery, PhoenixKit, UltAccelerant }

public readonly record struct ApexDamageNumber( Vector3 WorldPos, float Damage, Color Color, bool Headshot, float CreatedAt );

/// <summary>
/// 1:1 Apex Legends player vitals: Body/Evo Shields (Lv. 1–5 with live damage-to-evolve progression),
/// Gold Armor 2x small-heal perk, Helmets (Lv. 1–4 headshot reduction &amp; Gold cooldown boost),
/// Consumables (Syringe, Med Kit, Shield Cell, Shield Battery, Phoenix Kit, Ultimate Accelerant),
/// passive Legend regen (Octane Swift Mend, Wattson Shield Regen), and floating damage feedback.
/// </summary>
[Title( "Apex Legends Player Vitals" ), Category( "Source 1" )]
public sealed class ApexPlayerVitals : Component
{
	private PlayerController _player;
	private float _lastTrackedHealth = 100f;
	private TimeSince _sinceDamaged = 10f;
	private float _regenAccum;

	// Armor & Helmet (disabled by default; equip from loot or the Apex Settings menu)
	public ApexArmorTier ArmorTier { get; private set; } = ApexArmorTier.None;
	public ApexHelmetTier HelmetTier { get; private set; } = ApexHelmetTier.None;
	public float Shield { get; private set; } = 0f;
	public float BonusShield { get; private set; } // Revenant Forged Shadows / Conduit / Gibraltar Gun Shield
	public float EvoDamageToNext { get; private set; } = 0f;
	public bool IsInvulnerable { get; set; } // Wraith Into the Void

	public float MaxShield => ArmorTier switch
	{
		ApexArmorTier.Common => 50f,
		ApexArmorTier.Rare => 75f,
		ApexArmorTier.Epic => 100f,
		ApexArmorTier.Legendary => 100f,
		ApexArmorTier.Mythic => 125f,
		_ => 0f
	};

	public float HeadshotReduction => HelmetTier switch
	{
		ApexHelmetTier.Common => 0.20f,
		ApexHelmetTier.Rare => 0.40f,
		ApexHelmetTier.Epic => 0.50f,
		ApexHelmetTier.Legendary => 0.50f,
		_ => 0f
	};

	public float AbilityCooldownScale => HelmetTier == ApexHelmetTier.Legendary ? 0.80f : 1.0f;

	// Consumables inventory
	public Dictionary<ApexConsumableKind, int> Consumables { get; } = new()
	{
		[ApexConsumableKind.Syringe] = 4,
		[ApexConsumableKind.MedKit] = 1,
		[ApexConsumableKind.ShieldCell] = 4,
		[ApexConsumableKind.ShieldBattery] = 2,
		[ApexConsumableKind.PhoenixKit] = 1,
		[ApexConsumableKind.UltAccelerant] = 1,
	};

	// Active heal channel
	public ApexConsumableKind? ActiveConsumable { get; private set; }
	public float ConsumableProgress { get; private set; }
	private float _consumableDuration;
	private TimeSince _consumableStarted;

	// Floating Apex damage numbers & status banner
	public List<ApexDamageNumber> DamagePopups { get; } = [];
	public string BannerText { get; private set; }
	public Color BannerColor { get; private set; } = Color.White;
	private TimeUntil _bannerUntil;

	public bool HasBanner => _bannerUntil > 0f && !string.IsNullOrEmpty( BannerText );

	public float CurrentHealth
	{
		get
		{
			var hc = Source1.Npcs.HealthOf( GameObject );
			return hc is not null ? hc.Health : 100f;
		}
		set
		{
			var hc = Source1.Npcs.HealthOf( GameObject );
			if ( hc is not null )
				hc.Health = Math.Clamp( value, 0f, MathF.Max( 100f, hc.MaxHealth ) );
		}
	}

	public float MaxHealth
	{
		get
		{
			var hc = Source1.Npcs.HealthOf( GameObject );
			return hc is not null ? MathF.Max( 100f, hc.MaxHealth ) : 100f;
		}
	}

	protected override void OnStart()
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
		_lastTrackedHealth = CurrentHealth;
	}

	public static Color ArmorColor( ApexArmorTier tier ) => tier switch
	{
		ApexArmorTier.Common => new( 0.88f, 0.90f, 0.94f ),
		ApexArmorTier.Rare => new( 0.22f, 0.66f, 1.0f ),
		ApexArmorTier.Epic => new( 0.74f, 0.30f, 1.0f ),
		ApexArmorTier.Legendary => new( 1.0f, 0.80f, 0.18f ),
		ApexArmorTier.Mythic => new( 1.0f, 0.20f, 0.18f ),
		_ => new( 0.45f, 0.48f, 0.52f )
	};

	public static string ConsumableName( ApexConsumableKind kind ) => kind switch
	{
		ApexConsumableKind.Syringe => "Syringe",
		ApexConsumableKind.MedKit => "Med Kit",
		ApexConsumableKind.ShieldCell => "Shield Cell",
		ApexConsumableKind.ShieldBattery => "Shield Battery",
		ApexConsumableKind.PhoenixKit => "Phoenix Kit",
		ApexConsumableKind.UltAccelerant => "Ultimate Accelerant",
		_ => kind.ToString()
	};

	public static float ConsumableDuration( ApexConsumableKind kind ) => kind switch
	{
		ApexConsumableKind.ShieldCell => 3.0f,
		ApexConsumableKind.Syringe => 5.0f,
		ApexConsumableKind.ShieldBattery => 5.0f,
		ApexConsumableKind.UltAccelerant => 7.0f,
		ApexConsumableKind.MedKit => 8.0f,
		ApexConsumableKind.PhoenixKit => 10.0f,
		_ => 3.0f
	};

	public void ShowBanner( string text, Color color, float duration = 2.6f )
	{
		BannerText = text;
		BannerColor = color;
		_bannerUntil = duration;
	}

	public void AddConsumable( ApexConsumableKind kind, int count = 1 )
	{
		Consumables[kind] = Consumables.GetValueOrDefault( kind ) + count;
		ShowBanner( $"+{count} {ConsumableName( kind )}", new Color( 0.35f, 0.92f, 1f ), 1.8f );
	}

	public bool TryEquipArmor( ApexArmorTier tier, out ApexArmorTier previous )
	{
		previous = ArmorTier;
		if ( tier == ArmorTier && Shield >= MaxShield ) return false;
		ArmorTier = tier;
		Shield = MaxShield;
		EvoDamageToNext = tier switch
		{
			ApexArmorTier.Common => 150f,
			ApexArmorTier.Rare => 300f,
			ApexArmorTier.Epic => 750f,
			_ => 0f
		};
		ShowBanner( tier == ApexArmorTier.None ? "Body Shield Unequipped" : $"{tier} Body Shield Equipped ({(int)MaxShield} SP)", ArmorColor( tier ), 2.4f );
		ApexMilesPlayer.Play( "FiringRangeMu1_UI_Box_PickUp_End_1P", GameObject, world: false, volume: 0.75f );
		return true;
	}

	public bool TryEquipHelmet( ApexHelmetTier tier, out ApexHelmetTier previous )
	{
		previous = HelmetTier;
		if ( tier <= HelmetTier ) return false;
		HelmetTier = tier;
		ShowBanner( $"{tier} Helmet Equipped", ArmorColor( (ApexArmorTier)(int)tier ), 2.2f );
		ApexMilesPlayer.Play( "FiringRangeMu1_UI_Box_PickUp_End_1P", GameObject, world: false, volume: 0.75f );
		return true;
	}

	public void AddShield( float amount )
	{
		if ( MaxShield <= 0f ) return;
		Shield = MathF.Min( MaxShield, Shield + amount );
	}

	public void AddHealth( float amount )
	{
		CurrentHealth = MathF.Min( MaxHealth, CurrentHealth + amount );
		_lastTrackedHealth = CurrentHealth;
	}

	public void SetBonusShield( float amount )
	{
		BonusShield = MathF.Max( 0f, amount );
	}

	/// <summary>Called when the player damages an enemy: drives floating damage numbers &amp; Evo Shield leveling!</summary>
	public void OnDamageDealt( float damage, Vector3 hitPos, bool headshot, Color? shieldColor )
	{
		if ( damage <= 0f ) return;
		var col = headshot ? new Color( 1f, 0.85f, 0.16f ) : (shieldColor ?? new Color( 1f, 0.26f, 0.20f ));
		DamagePopups.Add( new( hitPos + Vector3.Up * 8f, damage, col, headshot, Time.Now ) );
		if ( DamagePopups.Count > 24 )
			DamagePopups.RemoveAt( 0 );

		// Evo Shield progression! (White -> Blue -> Purple -> Red Mythic)
		if ( ArmorTier is ApexArmorTier.Common or ApexArmorTier.Rare or ApexArmorTier.Epic )
		{
			EvoDamageToNext -= damage;
			if ( EvoDamageToNext <= 0f )
			{
				var next = ArmorTier switch
				{
					ApexArmorTier.Common => ApexArmorTier.Rare,
					ApexArmorTier.Rare => ApexArmorTier.Epic,
					ApexArmorTier.Epic => ApexArmorTier.Mythic,
					_ => ArmorTier
				};
				ArmorTier = next;
				Shield = MathF.Min( MaxShield, Shield + 25f );
				EvoDamageToNext = next switch
				{
					ApexArmorTier.Rare => 300f,
					ApexArmorTier.Epic => 750f,
					_ => 0f
				};
				ShowBanner( $"EVO SHIELD EVOLVED -> {next.ToString().ToUpperInvariant()}!", ArmorColor( next ), 3.2f );
				ApexMilesPlayer.Play( "FiringRangeMu1_UI_Box_PickUp_End_1P", GameObject, world: false, volume: 0.95f );
				ApexEffects.SpawnShieldCrack( Scene, WorldPosition + Vector3.Up * 40f, ArmorColor( next ) );
			}
		}
	}

	public bool TryStartConsumable( ApexConsumableKind kind )
	{
		if ( ActiveConsumable is not null ) return false;
		if ( Consumables.GetValueOrDefault( kind ) <= 0 )
		{
			ShowBanner( $"No {ConsumableName( kind )} left", new Color( 1f, 0.4f, 0.25f ), 1.4f );
			return false;
		}
		if ( kind is ApexConsumableKind.Syringe or ApexConsumableKind.MedKit && CurrentHealth >= MaxHealth - 0.5f )
			return false;
		if ( kind is ApexConsumableKind.ShieldCell or ApexConsumableKind.ShieldBattery && Shield >= MaxShield - 0.5f )
			return false;
		if ( kind == ApexConsumableKind.PhoenixKit && CurrentHealth >= MaxHealth - 0.5f && Shield >= MaxShield - 0.5f )
			return false;

		ActiveConsumable = kind;
		_consumableDuration = ConsumableDuration( kind );
		_consumableStarted = 0;
		ConsumableProgress = 0f;
		ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", GameObject, world: false, volume: 0.55f );
		return true;
	}

	public void TrySmartHeal()
	{
		var missingShield = MaxShield - Shield;
		var missingHealth = MaxHealth - CurrentHealth;

		if ( missingShield >= 50f && missingHealth >= 50f && Consumables.GetValueOrDefault( ApexConsumableKind.PhoenixKit ) > 0 )
		{
			TryStartConsumable( ApexConsumableKind.PhoenixKit );
			return;
		}
		if ( missingShield >= 50f && Consumables.GetValueOrDefault( ApexConsumableKind.ShieldBattery ) > 0 )
		{
			TryStartConsumable( ApexConsumableKind.ShieldBattery );
			return;
		}
		if ( missingShield > 0.5f && Consumables.GetValueOrDefault( ApexConsumableKind.ShieldCell ) > 0 )
		{
			TryStartConsumable( ApexConsumableKind.ShieldCell );
			return;
		}
		if ( missingHealth >= 50f && Consumables.GetValueOrDefault( ApexConsumableKind.MedKit ) > 0 )
		{
			TryStartConsumable( ApexConsumableKind.MedKit );
			return;
		}
		if ( missingHealth > 0.5f && Consumables.GetValueOrDefault( ApexConsumableKind.Syringe ) > 0 )
		{
			TryStartConsumable( ApexConsumableKind.Syringe );
			return;
		}
		if ( Consumables.GetValueOrDefault( ApexConsumableKind.UltAccelerant ) > 0 )
			TryStartConsumable( ApexConsumableKind.UltAccelerant );
	}

	public void CancelConsumable()
	{
		ActiveConsumable = null;
		ConsumableProgress = 0f;
	}

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() || _player.IsProxy )
			return;

		// Expire old floating damage popups (> 0.9s)
		for ( var i = DamagePopups.Count - 1; i >= 0; i-- )
		{
			if ( Time.Now - DamagePopups[i].CreatedAt > 0.95f )
				DamagePopups.RemoveAt( i );
		}

		// 1. Intercept incoming health damage into Apex Shields / Invulnerability!
		var hp = CurrentHealth;
		if ( hp < _lastTrackedHealth - 0.05f )
		{
			var rawDmg = _lastTrackedHealth - hp;
			_sinceDamaged = 0;

			if ( IsInvulnerable )
			{
				CurrentHealth = _lastTrackedHealth;
			}
			else
			{
				var remaining = rawDmg;
				if ( BonusShield > 0f )
				{
					var absorb = MathF.Min( BonusShield, remaining );
					BonusShield -= absorb;
					remaining -= absorb;
				}
				if ( remaining > 0f && Shield > 0f )
				{
					var absorb = MathF.Min( Shield, remaining );
					Shield -= absorb;
					remaining -= absorb;
					if ( Shield <= 0.01f )
					{
						Shield = 0f;
						ShowBanner( "SHIELD CRACKED!", new Color( 0.35f, 0.85f, 1f ), 1.6f );
						ApexEffects.SpawnShieldCrack( Scene, WorldPosition + Vector3.Up * 44f, ArmorColor( ArmorTier ) );
						ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", GameObject, world: false, volume: 0.9f );
					}
				}
				// Restore absorbed damage to health!
				if ( remaining < rawDmg )
					CurrentHealth = MathF.Min( MaxHealth, _lastTrackedHealth - remaining );

				// Bangalore Double Time passive: +30% sprint speed for 2s when taking fire!
				if ( Components.Get<ApexLegendController>()?.ActiveLegend == ApexLegendId.Bangalore )
					Components.Get<ApexPlayerMovement>()?.ApplySpeedBuff( 1.30f, 2.0f );
			}
		}
		_lastTrackedHealth = CurrentHealth;

		// 2. Passive Legend health / shield regeneration
		var legend = Components.Get<ApexLegendController>()?.ActiveLegend;
		if ( _sinceDamaged > 6.0f )
		{
			if ( legend == ApexLegendId.Octane && CurrentHealth < MaxHealth )
			{
				// Swift Mend: +1.5 HP/s after 6s out of combat
				_regenAccum += Time.Delta * 1.5f;
				if ( _regenAccum >= 1f )
				{
					AddHealth( MathF.Floor( _regenAccum ) );
					_regenAccum %= 1f;
				}
			}
			else if ( legend == ApexLegendId.Wattson && Shield < MaxShield )
			{
				// Spark of Genius: +0.5 SP/s passive shield regen
				Shield = MathF.Min( MaxShield, Shield + Time.Delta * 0.5f );
			}
		}

		// 3. Consumable quick-use hotkeys (Slot4 = Smart Heal, Slot5 = Shield, Slot6 = Med, Slot7 = Phoenix/UltAccel)
		if ( Input.Pressed( "slot4" ) )
			TrySmartHeal();
		else if ( Input.Pressed( "slot5" ) )
		{
			if ( MaxShield - Shield >= 50f && Consumables.GetValueOrDefault( ApexConsumableKind.ShieldBattery ) > 0 )
				TryStartConsumable( ApexConsumableKind.ShieldBattery );
			else
				TryStartConsumable( ApexConsumableKind.ShieldCell );
		}
		else if ( Input.Pressed( "slot6" ) )
		{
			if ( MaxHealth - CurrentHealth >= 50f && Consumables.GetValueOrDefault( ApexConsumableKind.MedKit ) > 0 )
				TryStartConsumable( ApexConsumableKind.MedKit );
			else
				TryStartConsumable( ApexConsumableKind.Syringe );
		}
		else if ( Input.Pressed( "slot7" ) )
		{
			if ( (CurrentHealth < MaxHealth - 10f || Shield < MaxShield - 10f) && Consumables.GetValueOrDefault( ApexConsumableKind.PhoenixKit ) > 0 )
				TryStartConsumable( ApexConsumableKind.PhoenixKit );
			else
				TryStartConsumable( ApexConsumableKind.UltAccelerant );
		}

		// 4. Advance active consumable channel
		if ( ActiveConsumable is { } active )
		{
			if ( Input.Down( "attack1" ) || Input.Down( "run" ) )
			{
				CancelConsumable();
			}
			else
			{
				ConsumableProgress = Math.Clamp( (float)_consumableStarted / MathF.Max( 0.1f, _consumableDuration ), 0f, 1f );
				if ( ConsumableProgress >= 1f )
					FinishConsumable( active );
			}
		}
	}

	private void FinishConsumable( ApexConsumableKind kind )
	{
		ActiveConsumable = null;
		ConsumableProgress = 0f;
		Consumables[kind] = Math.Max( 0, Consumables.GetValueOrDefault( kind ) - 1 );

		var goldPerk = ArmorTier == ApexArmorTier.Legendary; // Gold Armor doubles Syringe & Shield Cell!
		switch ( kind )
		{
			case ApexConsumableKind.Syringe:
				AddHealth( goldPerk ? 50f : 25f );
				break;
			case ApexConsumableKind.MedKit:
				AddHealth( MaxHealth );
				break;
			case ApexConsumableKind.ShieldCell:
				AddShield( goldPerk ? 50f : 25f );
				break;
			case ApexConsumableKind.ShieldBattery:
				AddShield( MaxShield );
				break;
			case ApexConsumableKind.PhoenixKit:
				AddHealth( MaxHealth );
				AddShield( MaxShield );
				break;
			case ApexConsumableKind.UltAccelerant:
				Components.Get<ApexLegendController>()?.AddUltimateCharge( 0.35f );
				break;
		}
		ShowBanner( $"{ConsumableName( kind )} Applied", new Color( 0.32f, 1f, 0.55f ), 1.8f );
		ApexMilesPlayer.Play( "FiringRangeMu1_UI_Box_PickUp_End_1P", GameObject, world: false, volume: 0.8f );
	}
}
