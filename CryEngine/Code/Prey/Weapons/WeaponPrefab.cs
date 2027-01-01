using System.Linq;
using Sandbox;
using Sandbox.Mounting;

namespace Prey;

/// <summary>A weapon to pick up. The sandbox lists these with its own, and hands one over when it's spawned.</summary>
internal sealed class WeaponPrefab : ResourceLoader<PreyGameMount>
{
	readonly WeaponKind kind;

	public WeaponPrefab( WeaponKind kind )
	{
		this.kind = kind;
		Tags.Add( "weapon" );
	}

	protected override object Load()
	{
		var model = Model.Load( Host.ModelUri( kind ) );
		if ( model is null || model.IsError )
			return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", kind.Title ).WithMetadata( "Group", "Prey Weapons" ).WithMetadata( "PreviewModel", Host.ModelUri( kind ) );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			// Other mods' scene systems may have put something of their own in here first, which would become the prefab
			foreach ( var stray in Game.ActiveScene.Children.ToArray() )
				stray.DestroyImmediate();
			Create( model );
		}
		return builder.Create();
	}

	void Create( Model model )
	{
		var root = new GameObject( true, kind.Title ) { NetworkMode = NetworkMode.Object };
		root.Tags.Add( "removable" );
		var pickup = new GameObject( root, true, "Model" ).AddComponent<ModelRenderer>();
		pickup.Model = model;
		var box = root.AddComponent<BoxCollider>();
		(box.Center, box.Scale) = (model.Bounds.Center, model.Bounds.Size);
		root.AddComponent<Rigidbody>().MassOverride = kind.Mass;

		PreyWeapon weapon = kind.Use switch
		{
			WeaponUse.Stun => root.AddComponent<PreyStunGun>(), WeaponUse.Foam => root.AddComponent<PreyFoamGun>(), WeaponUse.Beam => root.AddComponent<PreyBeam>(),
			WeaponUse.Dart => root.AddComponent<PreyDartGun>(), WeaponUse.Wrench => root.AddComponent<PreyWrench>(), WeaponUse.Grenade => root.AddComponent<PreyGrenade>(),
			WeaponUse.Neuromod => root.AddComponent<PreyNeuromod>(),
			_ => root.AddComponent<PreyGun>(),
		};
		weapon.KindId = kind.Id;
		weapon.Pickup = pickup;
		weapon.DisplayName = kind.Title;
		weapon.HoldType = kind.Hold;
		weapon.Handedness = kind.Hold == WeaponHolds.Melee || kind.Hold == WeaponHolds.Throwable ? BaseCombatWeapon.WeaponHandedness.Right : BaseCombatWeapon.WeaponHandedness.Both;
		weapon.PreferredSlot = kind.Slot;
		weapon.PrimaryDelay = kind.Delay;
		weapon.PrimaryAutomatic = kind.Automatic;

		var lengths = Host.GetLengths( kind );
		weapon.DeployTime = System.Math.Clamp( lengths["select"] * 0.75f, 0.3f, 0.9f );
		weapon.UsesAmmo = weapon.UsesClips = kind.Clip > 0;
		if ( kind.Clip > 0 )
		{
			weapon.ClipMaxSize = kind.Clip;
			weapon.IncrementalReloading = weapon.CanCancelReload = kind.OneByOne;
			weapon.ReloadTime = lengths["reload"];
			weapon.ReloadStartTime = kind.OneByOne ? lengths["reload_in"] + lengths["reload"] : 0;
			weapon.AutoReload = true;
		}
		weapon.Ballistics = new BaseCombatWeapon.BallisticConfig
		{
			Damage = kind.Damage, Pellets = kind.Pellets, Range = kind.Range * Space.Metre, Radius = 1, Force = kind.Push,
			SpreadBase = Vector2.One * kind.Spread, SpreadGrowth = Vector2.One * kind.Growth, SpreadRecovery = 0.3f,
		};
		weapon.UsableByNpcs = kind.People is not null;
		if ( kind.People is { } people )
			weapon.Npc = weapon.Npc with { MinRange = people.Least * Space.Metre, MaxRange = people.Most * Space.Metre };
	}
}
