using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class ModelCycler : Cycler, Component.IDamageable
{
	internal override bool CanSpeakSentence( bool followersOnly ) => !followersOnly;

	public readonly record struct Playback( int Sequence, float Offset, float Started, bool Playing )
	{
		public float Time => Offset + (Playing ? Sandbox.Time.Now - Started : 0);
	}

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( Apply ) )] public Playback State { get; set; }

	internal static ModelCycler Create( HalfLifeMount mount, Entity entity )
	{
		var probe = entity.ClassName == "cycler_prdroid";
		var name = probe ? "models/prdroid.mdl" : entity.GetString( "model" );
		if ( string.IsNullOrEmpty( name ) || mount.FindMountPath( name ) is not { } file ) return null;
		var path = $"mount://{mount.Ident}/{file}.vmdl";
		if ( Model.Load( path ) is not { IsError: false, AnimationCount: > 0 } model ||
			mount.GetByPath( path ) is not ModelLoader loader ) return null;

		var go = MapBuilder.CreatePoint( entity );
		if ( probe ) go.WorldPosition += Vector3.Up * 16;
		go.WorldRotation = Rotation.Identity;
		var visual = new GameObject( go, true, "Model" ) { LocalRotation = entity.Rotation };
		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		MapBuilder.ApplyBody( renderer, entity );

		var hull = go.AddComponent<BoxCollider>();
		hull.Static = true;
		hull.Center = probe ? Vector3.Zero : Vector3.Up * 36;
		hull.Scale = new Vector3( 32, 32, probe ? 32 : 72 );
		var cycler = go.AddComponent<ModelCycler>();
		cycler.Renderer = renderer;
		var sequence = entity.GetInt( "sequence" );
		if ( (uint)sequence >= model.AnimationCount ) sequence = 0;
		var frame = entity.GetFloat( "frame" ).Clamp( 0, 255 );
		var clip = loader.Sequences.FirstOrDefault( s => s.Name == model.GetAnimationName( sequence ) );
		cycler.State = new( sequence, frame / 256f * (clip?.Duration ?? 0), 0, sequence == 0 && frame == 0 );
		return cycler;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost && State.Playing && State.Started == 0 )
			State = State with { Started = Time.Now };
		Apply( State, State );
	}

	void Apply( Playback previous, Playback current )
	{
		if ( !Renderer.IsValid() || Renderer.Model is not { } model || (uint)current.Sequence >= model.AnimationCount ) return;
		Renderer.Sequence.Name = model.GetAnimationName( current.Sequence );
		Renderer.Sequence.Looping = true;
		Renderer.PlaybackRate = current.Playing ? 1 : 0;
		if ( Renderer.SceneModel.IsValid() && Renderer.Sequence.Duration > 0 )
			Renderer.Sequence.Time = current.Time % Renderer.Sequence.Duration;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( CanTrigger && Networking.IsHost )
			State = new( State.Sequence, State.Time, Time.Now, !State.Playing );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !CanTrigger || !Networking.IsHost || !Renderer.IsValid() || Renderer.Model is not { AnimationCount: > 0 } model ) return;
		State = State.Playing ? new( (State.Sequence + 1) % model.AnimationCount, 0, Time.Now, true )
			: State with { Offset = State.Offset + 0.1f };
	}
}
