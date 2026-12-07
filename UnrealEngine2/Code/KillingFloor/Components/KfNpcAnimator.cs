using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// The Killing Floor side of any KF NPC, whatever engine NPC class drives it (<see cref="KfZed"/> on
/// <see cref="BaseNpc"/>, <see cref="KfSurvivor"/> on <see cref="BaseCombatNpc"/>):
/// <list type="bullet">
/// <item>loads the generated KF animation graph (<see cref="Loaders.KfNpcGraph"/>) onto the NPC's renderer;</item>
/// <item>feeds it the <c>speed</c> parameter from the engine's animation layer;</item>
/// <item>turns the layer's one-shot triggers (<c>attack</c>, <c>hit</c>, specials) into <c>b_&lt;name&gt;</c> graph triggers;</item>
/// <item>plays KF's pain and death sounds on every client.</item>
/// </list>
/// </summary>
[Title( "Killing Floor NPC Animator" )]
[Category( "Killing Floor" )]
[Icon( "directions_run" )]
public sealed class KfNpcAnimator : Component
{
	/// <summary>The generated graph (<c>mount://killingfloor/animations/npcs/...</c>), loaded on start like the WolfET soldier does.</summary>
	[Property] public string AnimationGraph { get; set; }
	/// <summary>
	/// The model, put on the NPC's renderer when it spawns. The prefab leaves the renderer empty so the spawn menu stands
	/// the NPC on the floor (see <see cref="Prefabs.KfNpcPrefab"/>).
	/// </summary>
	[Property] public string ModelPath { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent PainSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent DeathSound { get; set; }

	BaseNpc Npc => _npc.IsValid() ? _npc : _npc = GetComponent<BaseNpc>();
	BaseNpc _npc;
	Sandbox.Npcs.Layers.AnimationLayer _subscribed;
	TimeSince _lastPain, _lastFlinch;

	protected override void OnAwake()
	{
		if ( Npc?.Renderer is { } renderer && renderer.Model is null && !string.IsNullOrEmpty( ModelPath ) )
			renderer.Model = Model.Load( ModelPath );
	}

	protected override void OnStart()
	{
		if ( Npc?.Renderer is { } renderer && !string.IsNullOrEmpty( AnimationGraph ) && Sandbox.Animation.Graph.Load( AnimationGraph ) is { } graph )
			renderer.Animation.Graph = graph;
	}

	protected override void OnEnabled() => Subscribe();

	protected override void OnDisabled()
	{
		if ( _subscribed.IsValid() ) _subscribed.Triggered -= OnTriggered;
		_subscribed = null;
	}

	// The NPC's layers may be added after this component, so keep trying until there is one.
	void Subscribe()
	{
		if ( _subscribed.IsValid() || Npc?.Animation is not { } layer ) return;
		_subscribed = layer;
		layer.Triggered += OnTriggered;
	}

	protected override void OnUpdate()
	{
		Subscribe();
		if ( Npc is { Renderer: { } renderer, Animation: { } layer } )
		{
			renderer.Animation.Parameters.TrySet( "speed", layer.MoveVelocity.WithZ( 0 ).Length );
			// A survivor animates with its weapon's KF set (KfNpcGraph's kf_weapon), as KF picks the attachment's anims.
			if ( Npc is BaseCombatNpc { Weapon: KfWeapon { AnimSet: { } set } } && set != _weaponSet )
			{
				_weaponSet = set;
				renderer.Animation.Parameters.Set( Loaders.KfNpcGraph.WeaponParameter, set );
			}
		}
	}

	string _weaponSet;

	/// <summary>Plays a one-shot clip on every client: <c>attack</c>, <c>hit</c> or a special such as <c>rage</c>.</summary>
	public void PlayGesture( string name ) => Npc?.Animation?.Trigger( name );

	void OnTriggered( string name ) => Npc?.Renderer?.Animation.Parameters.TryTrigger( $"b_{name}" );

	/// <summary>
	/// Plays a hit reaction (at most every 0.1 s, KF's <c>LastPainTime</c> gap) and the pain sound (at most twice a
	/// second). <paramref name="gesture"/> is <c>hit</c> for a full-body flinch or <c>hit_f/b/l/r</c> for KF's
	/// upper-body directional ones; null plays none.
	/// </summary>
	public void OnHurt( string gesture = "hit" )
	{
		if ( gesture is not null && _lastFlinch >= 0.1f )
		{
			_lastFlinch = 0;
			PlayGesture( gesture );
		}
		if ( _lastPain < 0.5f ) return;
		_lastPain = 0;
		PlaySound( PainSound );
	}

	public void OnDied() => PlaySound( DeathSound );

	/// <summary>Plays a sound on every client, from the host.</summary>
	public void PlaySound( SoundEvent sound )
	{
		if ( sound is not null ) BroadcastSound( sound );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BroadcastSound( SoundEvent sound )
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( sound );
	}

	/// <summary>The engine's ragdoll copies the model's own materials; give it the same stock-material swap as the NPC.</summary>
	public static GameObject FixRagdoll( GameObject ragdoll )
	{
		if ( ragdoll.IsValid() && KfStockMaterials.Enabled )
			foreach ( var renderer in ragdoll.GetComponentsInChildren<ModelRenderer>( true ) )
				KfStockMaterials.Apply( renderer );
		return ragdoll;
	}
}
