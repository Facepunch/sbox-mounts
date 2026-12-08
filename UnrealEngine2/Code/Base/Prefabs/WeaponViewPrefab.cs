using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace UnrealEngine2.Base;

internal class WeaponViewPrefab( string modelPath, string graphPath, string[] skins ) : ResourceLoader<GameMount>
{
	internal sealed record Part( string Socket, string Model, float Scale, string[] Skins, bool Skinned, string PoseGraph = null );
	public string ModelPath { get; set; } = modelPath;
	public Part Attachment { get; set; }
	public Dictionary<string, string> NotifyEffects { get; set; }
	internal record struct NotifyCue( string Sample, float MinPitch = 1, float MaxPitch = 1 );
	public Dictionary<string, NotifyCue> NotifySounds { get; } = new();
	protected virtual BaseWeaponModel AddWeaponModel( SkinnedModelRenderer renderer ) => renderer.GameObject.AddComponent<BaseWeaponModel>();

	protected override object Load()
	{
		var model = Model.Load( $"mount://{Host.Ident}/{ModelPath}" );
		var graph = Graph.Load( $"mount://{Host.Ident}/{graphPath}" );
		if ( model is not { IsError: false } || graph is null ) return null;

		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "View Model" );
			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			ModelSkins.Apply( renderer, Host.Ident, skins );
			renderer.UseAnimGraph = true;
			renderer.Animation.Graph = graph;
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			if ( Attachment is { } part )
			{
				renderer.CreateAttachments = true;
				var socket = renderer.GetAttachmentObject( part.Socket );
				if ( socket is null && model.Bones.GetBone( part.Socket ) is { } bone )
				{
					renderer.CreateBoneObjects = true;
					socket = renderer.GetBoneObject( bone );
				}
				if ( socket is null ) return null;
				var visual = new GameObject( socket, true, "Attachment" ) { LocalScale = Vector3.One * part.Scale };
				var attached = visual.AddComponent<SkinnedModelRenderer>();
				attached.Model = Model.Load( $"mount://{Host.Ident}/{part.Model}" );
				if ( part.PoseGraph is not null )
				{
					attached.UseAnimGraph = true;
					attached.Animation.Graph = Graph.Load( $"mount://{Host.Ident}/{part.PoseGraph}" );
				}
				ModelSkins.Apply( attached, Host.Ident, part.Skins );
				attached.RenderOptions.Game = false;
				attached.RenderOptions.Overlay = true;
			}
			AddWeaponModel( renderer ).Renderer = renderer;
			if ( NotifyEffects is not null )
			{
				renderer.CreateBoneObjects = true;
				var effects = root.AddComponent<AnimationEffects>();
				foreach ( var (name, path) in NotifyEffects )
					effects.Prefabs[name] = GameObject.GetPrefab( $"mount://{Host.Ident}/{path}" );
			}
			var audio = root.AddComponent<AnimationSounds>();
			foreach ( var (notify, cue) in NotifySounds )
			{
				audio.NotifySounds ??= new();
				audio.NotifySounds[notify] = new( SoundFile.Load( $"mount://{Host.Ident}/sounds/{cue.Sample}.vsnd" ), cue.MinPitch, cue.MaxPitch );
			}
		}
		return builder.Create();
	}
}
