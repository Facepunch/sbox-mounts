using Sandbox;
using System.Linq;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// Map item and Q-menu item use the same host receiver. Ownership lives on a
// separate network object per player, so neither deletion nor a second player
// can take a previously collected pack away.
[Title( "SOTE Jetpack" )]
public sealed class JetPickup : Component, Component.INetworkListener
{
	[Property] public bool ConsumeOnPickup { get; set; }
	[Property] public bool IssueOnEntry { get; set; }
	JetBank bank;
	ModelRenderer display;
	float retry;
	bool authority;

	void INetworkListener.OnBecameHost( Connection previous ) => authority = true;

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		authority = Networking.IsHost;
		if ( !IssueOnEntry ) display = GetComponent<ModelRenderer>() ?? GetComponentInChildren<ModelRenderer>( true );
		Bind();
	}

	void Bind()
	{
		retry = Time.Now + 1;
		bank = JetBank.Current();
		if ( display.IsValid() && bank != null ) display.Model = bank.Pickup;
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( bank == null || bank.Retired )
		{
			if ( Time.Now >= retry ) Bind();
			return;
		}
		if ( !authority || !Networking.IsHost ) return;
		try
		{
			bool indexed = false;
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !player.Active || player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
				if ( !IssueOnEntry && !WithinReach( WorldPosition - player.WorldPosition ) ) continue;
				if ( !indexed )
				{
					wearers ??= new();
					owners ??= new();
					foreach ( var pack in Scene.GetAllComponents<Jetpack>() ) Index( pack );
					indexed = true;
				}
				if ( wearers.Contains( player ) || player.Network.Owner is {} owner && owners.Contains( owner ) ) continue;
				if ( !IssueOnEntry )
				{
					var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up, player.WorldPosition + Vector3.Up * 48 )
						.IgnoreGameObjectHierarchy( GameObject ).Run();
					if ( hit.Hit && !ImperialTargets.BelongsTo( hit.GameObject, player ) ) continue;
				}
				var granted = Jetpack.Grant( player, !IssueOnEntry );
				if ( !granted.IsValid() ) continue;
				if ( ConsumeOnPickup )
				{
					GameObject.Destroy();
					return;
				}
				Index( granted );
			}
		}
		finally
		{
			wearers?.Clear();
			owners?.Clear();
		}
	}

	// Scratch is bounded by this scene's equipment and cleared every pass.
	// A reconnect can have a new controller but still own the original pack.
	HashSet<PlayerController> wearers;
	HashSet<Connection> owners;
	void Index( Jetpack pack )
	{
		if ( !pack.IsValid() || !pack.Active ) return;
		if ( pack.Wearer.IsValid() ) wearers.Add( pack.Wearer );
		if ( pack.Network.Owner is {} owner ) owners.Add( owner );
	}

	// 408840, Humn collision radius 2.25 and vertical limits 0..6.
	internal static bool WithinReach( Vector3 delta )
	{
		const float unit = PcMeshes.Scale, radius = 1.6f * 2.25f * unit;
		return delta.x * delta.x + delta.y * delta.y < radius * radius &&
			delta.z >= -.75f * unit && delta.z <= 6 * unit;
	}
}

public sealed partial class Jetpack : Component
{
	[Sync( SyncFlags.FromHost )] public PlayerController Wearer { get; private set; }
	[Sync( SyncFlags.FromHost )] bool Collected { get; set; }
	[Sync] public bool Flying { get; private set; }
	[Sync] public bool Thrust { get; private set; }
	MapInstance map;
	string level;
	PlayerController attached;
	JetMotion motion;
	JetBank bank;
	float retry;
	bool announced;
	internal bool Malfunction;
	internal float FaultUntil;
	internal static Jetpack Grant( PlayerController player, bool collected )
	{
		var obj = new GameObject( false, "SOTE jetpack equipment" );
		var pack = obj.AddComponent<Jetpack>();
		pack.Wearer = player;
		pack.Collected = collected;
		pack.map = player.Scene.GetAllComponents<MapInstance>().FirstOrDefault();
		pack.level = pack.map?.MapName;
		obj.Enabled = true;
		if ( Networking.IsActive && (!player.Network.Active || !obj.NetworkSpawn( player.Network.Owner )) )
		{
			obj.Destroy();
			return null;
		}
		return pack;
	}

	bool CheckOwner()
	{
		if ( !Networking.IsHost ) return true;
		if ( level != null && (!map.IsValid() || map.MapName != level) )
		{
			GameObject.Destroy();
			return false;
		}
		if ( Wearer.IsValid() ) return true;
		var owner = Network.Owner;
		if ( owner == null || !owner.IsActive ) { GameObject.Destroy(); return false; }
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.Network.Owner != owner || !player.Active ) continue;
			Wearer = player;
			break;
		}
		return true;
	}

	void Attach()
	{
		attached = Wearer;
		if ( !attached.IsProxy )
		{
			motion = attached.GameObject.AddComponent<JetMotion>( false );
			motion.Pack = this;
			motion.Enabled = true;
			if ( !announced && Collected ) noticeUntil = Time.Now + 2;
			if ( !announced && Collected && bank.Chime != null )
			{
				var cue = Sound.Play( bank.Chime );
				if ( cue != null ) { cue.ListenLocal = true; cue.Volume = 30000f / 32700; }
			}
		}
		announced = true;
		CreateView();
	}

	void Detach()
	{
		if ( motion.IsValid() ) motion.Destroy();
		motion = null;
		weapon = null;
		armed = latched = false;
		hoverUntil = 0;
		clock = default;
		InWater = false;
		if ( !IsProxy ) Swimming = Flying = Thrust = false;
		attached = null;
		ClearView();
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || !CheckOwner() ) return;
		if ( attached != Wearer || !Wearer.IsValid() || bank?.Retired == true )
		{
			if ( attached != null || motion != null ) Detach();
		}
		if ( !Wearer.IsValid() || !Wearer.Active || Wearer.GetComponentInParent<IDamageable>() is not { Health: > 0 } )
		{
			if ( attached != null ) Detach();
			flight.Fuel = 100;
			return;
		}
		if ( bank == null || bank.Retired )
		{
			if ( Time.Now < retry ) return;
			retry = Time.Now + 1;
			bank = JetBank.Current();
			if ( bank == null ) return;
		}
		if ( !attached.IsValid() ) Attach();
		if ( !attached.IsProxy ) Control();
		UpdateEffects();
	}

	protected override void OnDisabled() => Detach();
}
