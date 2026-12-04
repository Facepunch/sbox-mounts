using Sandbox.Npcs;
using Sandbox.Animation;

namespace Diesel;

[Title( "PAYDAY Character Animation" ), Group( "PAYDAY" )]
public sealed class PaydayNpcAnimator : Component
{
	[Property] public string CharacterId { get; set; } = "civilian";
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public Model Model { get; set; }
	public string CurrentClip { get; private set; } = "idle";
	PaydayCharacter assets;
	Graph graph;
	float reloadTime, reloadWeight;
	bool wasReloading;

	protected override void OnStart()
	{
		// Prefab thumbnails render the neutral reference mesh without starting gameplay.
		if ( Renderer.IsValid() && Model is not null ) Renderer.Model = Model;
	}

	protected override void OnUpdate()
	{
		var npc = GetComponent<BaseNpc>();
		if ( !npc.IsValid() || !npc.Animation.IsValid() || !ResolveAssets() ) return;
		var velocity = (npc.Animation.IsCarried ? Vector3.Zero : npc.Animation.MoveVelocity).WithZ( 0 );
		string clip = npc is PaydayDisablerNpc { IsPlayingSpecialAnimation: true } ? "special"
			: npc is PaydayCivilian { Surrendered: true, Leader: null } ? "surrender"
			: MovementClip( npc, velocity );
		CurrentClip = clip;
		var parameters = Renderer.Animation.Parameters;
		parameters.TrySet( "action", clip );
		if ( clip == "special" && npc is PaydayDisablerNpc disabler )
			parameters.TrySet( "special_time", Math.Clamp( disabler.SpecialAnimationTime / assets.Clips[clip].Duration, 0, 1 ) );

		bool reloading = clip != "special" && npc is BaseCombatNpc { Weapon.IsReloading: true };
		if ( assets.AnimationPlans.TryGetValue( "reload", out var reload ) )
		{
			if ( reloading && !wasReloading ) reloadTime = 0;
			if ( reloading ) reloadTime += Time.Delta;
			float duration = reloading ? reload.DefaultBlend : reload.ExitBlend;
			float step = duration > 0 ? Time.Delta / duration : 1;
			reloadWeight = Math.Clamp( reloadWeight + (reloading ? step : -step), 0, 1 );
			parameters.TrySet( "reload_weight", reloadWeight );
			parameters.TrySet( "reload_time", Math.Clamp( reloadTime / assets.Clips["reload"].Duration, 0, 1 ) );
		}
		wasReloading = reloading;
	}

	string MovementClip( BaseNpc npc, Vector3 velocity )
	{
		if ( npc.Movement is not { } mover ) return "idle";
		float speed = velocity.Length;
		bool walking = CurrentClip.StartsWith( "walk" ), running = CurrentClip.StartsWith( "run" );
		// Ignore small ground corrections to prevent idle/locomotion transition jitter.
		float walk = mover.WalkSpeed;
		float run = Math.Max( walk, mover.RunSpeed );
		if ( speed < walk * (walking || running ? .025f : .05f) ) return "idle";
		float boundary = (walk + run) * .5f;
		float margin = Math.Abs( run - walk ) * .1f;
		string gait = speed > boundary + (running ? -margin : margin) ? "run" : "walk";
		var local = (npc.WorldRotation.Inverse * velocity).Normal;
		string direction = Math.Abs( local.x ) >= Math.Abs( local.y ) ? local.x < 0 ? "bwd" : "" : local.y > 0 ? "l" : "r";
		string previous = CurrentClip.Contains( '_' ) ? CurrentClip[(CurrentClip.IndexOf( '_' ) + 1)..] : "";
		Vector3 Axis( string value ) => value switch { "bwd" => Vector3.Backward, "l" => Vector3.Left, "r" => Vector3.Right, _ => Vector3.Forward };
		if ( (walking || running) && Vector3.Dot( local, Axis( previous ) ) + .1f >= Vector3.Dot( local, Axis( direction ) ) )
			direction = previous;
		string candidate = direction.Length == 0 ? gait : $"{gait}_{direction}";
		return assets.AnimationPlans.ContainsKey( candidate ) ? candidate : gait;
	}

	bool ResolveAssets()
	{
		if ( !Renderer.IsValid() ) return false;
		if ( graph is not null && Renderer.Animation.Graph == graph ) return true;
		if ( Sandbox.Mounting.Directory.Get( "payday" ) is not PaydayMount mount ) return false;
		assets = mount.Characters.GetValueOrDefault( CharacterId );
		if ( assets is null ) return false;
		if ( assets.AnimationPlans is null )
			assets.ConfigureAnimations( mount.Database, mount.NpcAnimationPlans( NpcDefinition.All.First( n => n.Id == CharacterId ) ) );
		graph = assets.GetNpcGraph( mount.Database );
		Renderer.Animation.Graph = graph;
		Renderer.UseAnimGraph = true;
		return true;
	}

	protected override void OnDisabled()
	{
		if ( Renderer.IsValid() && graph is not null && Renderer.Animation.Graph == graph )
			Renderer.Animation.Graph = null;
		graph = null;
	}
}
