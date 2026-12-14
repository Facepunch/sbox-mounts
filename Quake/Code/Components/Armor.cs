namespace Quake;

internal static class ArmorGrades
{
	internal const string Model = "progs/armor.mdl";
	internal static string Item( this Armor.Tier grade ) => $"items/armor_{grade.ToString().ToLowerInvariant()}.prefab";
	internal static int Capacity( this Armor.Tier grade ) => grade switch { Armor.Tier.Red => 200, Armor.Tier.Yellow => 150, _ => 100 };
	internal static float Absorption( this Armor.Tier grade ) => grade switch { Armor.Tier.Red => 0.8f, Armor.Tier.Yellow => 0.6f, _ => 0.3f };
}

[Hide]
public sealed class Armor : Component
{
	public enum Tier { Green, Yellow, Red }

	[Sync( SyncFlags.FromHost )] public Armor.Tier Grade { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Points { get; private set; }

	protected override void OnStart()
	{
		if ( Networking.IsHost && Network.Active ) Network.Refresh( this );
	}

	internal bool CanReplace( Armor.Tier grade ) => Grade.Absorption() * Points < grade.Absorption() * grade.Capacity();

	internal void Equip( Armor.Tier grade, int? points = null, int limit = 200 )
	{
		Grade = grade;
		Points = System.Math.Clamp( points ?? grade.Capacity(), 0, limit );
	}

	internal void Absorb( IDamageable.DamageEvent hit, bool copper )
	{
		if ( Points <= 0 ) return;
		if ( copper )
		{
			if ( hit.DamageInfo.Tags.Has( "drown" ) || hit.DamageInfo.Tags.Has( "noarmor" ) ) return;
			int absorbed = System.Math.Min( Points, Mods.Copper.ArmorSuit.SavedDamage( Grade, hit.AcceptedDamage ) );
			Points -= absorbed;
			hit.AcceptedDamage -= absorbed;
			return;
		}
		float absorption = Grade.Absorption();
		if ( hit.DamageInfo.Tags.Has( Nail.SuperLavaDamageTag ) ) absorption *= 0.5f;
		else if ( hit.DamageInfo.Tags.Has( Nail.LavaDamageTag ) ) return;
		int saved = System.Math.Min( Points, (int)System.MathF.Ceiling( hit.AcceptedDamage * absorption ) );
		Points -= saved;
		hit.AcceptedDamage = System.MathF.Ceiling( hit.AcceptedDamage - saved );
	}
}

public class ArmorPickup : BaseInventoryItem
{
	[Property] public Armor.Tier Grade { get; set; }
	[Property] public string SoundPath { get; set; }
	[Property] public Doo OnPickup { get; set; }

	private GameObject Recipient( BaseInventoryComponent inventory ) =>
		(inventory.GetComponentsInParent<IDamageable>().FirstOrDefault( x => x.Health > 0 && x.MaxHealth > 0 ) as Component)?.GameObject;

	protected virtual bool CanEquip( Armor armor ) => !armor.IsValid() || armor.CanReplace( Grade );
	protected virtual void Equip( Armor armor ) => armor.Equip( Grade );

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		Recipient( inventory ) is { } player && CanEquip( player.GetComponent<Armor>() );

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !Networking.IsHost || Recipient( inventory ) is not { } player ) return false;
		var armor = player.GetOrAddComponent<Armor>();
		if ( !CanEquip( armor ) ) return false;
		GetComponent<SupplyOrigin>()?.Collected( inventory );
		Equip( armor );
		if ( player.GetComponent<PlayerController>() is { } controller )
			PickupFeedback.Show( controller, "You got armor" );
		if ( SoundPath is not null ) MapAudio.Play( SoundPath, player.WorldPosition );
		inventory.RunDoo( OnPickup, c => c.SetArgument( "user", inventory.GameObject ) );
		GameObject.Destroy();
		return false;
	}
}
