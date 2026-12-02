using System;
using Sandbox.Rendering;

namespace Source1.Bgt;

internal sealed class StunAfterimage : IDisposable
{
	readonly CommandList _commands = new( "Dart stun afterimage" );
	readonly Material _material = Material.FromShader( "shaders/source1/stun_afterimage.shader" );
	CameraComponent _camera;
	Texture _frame;

	internal void Draw( CameraComponent camera, float strength )
	{
		var size = camera.ScreenRect.Size;
		if ( size.x < 1 || size.y < 1 ) return;
		_commands.Reset();
		if ( camera != _camera || _frame?.Width != (int)size.x || _frame?.Height != (int)size.y )
		{
			Dispose();
			_camera = camera;
			camera.AddCommandList( _commands, Stage.AfterPostProcess, 0 );
			// Freeze the scene once, before the HUD. Only the sampling offset and opacity animate.
			_frame = Texture.CreateRenderTarget().WithSize( (int)size.x, (int)size.y ).WithFormat( ImageFormat.R11G11B10F ).Create();
			_commands.Attributes.GrabFrameTexture( "StunFrame" );
			_commands.SetRenderTarget( RenderTarget.From( _frame ) );
			_commands.Attributes.Set( "StunBlend", 1f );
			_commands.Attributes.Set( "StunOffset", 0f );
			_commands.Blit( _material );
			_commands.ClearRenderTarget();
		}

		float offset = MathF.Cos( Time.Now * 40 ) * MathF.Sin( Time.Now * 17 ) * 32 * strength;
		_commands.Attributes.Set( "StunFrame", _frame );
		_commands.Attributes.Set( "StunBlend", strength * (150f / 255) );
		_commands.Attributes.Set( "StunOffset", offset / size.x );
		_commands.Blit( _material );
	}

	public void Dispose()
	{
		if ( _camera.IsValid() ) _camera.RemoveCommandList( _commands );
		_camera = null;
		_frame?.Dispose();
		_frame = null;
	}
}
