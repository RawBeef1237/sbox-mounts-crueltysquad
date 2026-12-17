// Minimal stand-ins for the s&box API surface the mount uses. Signatures follow how Facepunch's own
// mounts call these APIs; this only type-checks the mount, the real engine is the source of truth.
#pragma warning disable CS1591
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Sandbox
{
	public static class Log { public static void Warning( object o ) { } public static void Info( object o ) { } }
	public enum ImageFormat { None, RGBA8888, DXT1, DXT3, DXT5 }
	public class Texture
	{
		public static Texture2DBuilder Create( int w, int h, ImageFormat f = ImageFormat.RGBA8888 ) => new();
	}
	public class Texture2DBuilder
	{
		public Texture2DBuilder WithName( string n ) => this;
		public Texture2DBuilder WithFormat( ImageFormat f ) => this;
		public Texture2DBuilder WithSize( int w, int h ) => this;
		public Texture2DBuilder WithData( byte[] d ) => this;
		public Texture2DBuilder WithMips( int count = -1 ) => this;
		public Texture2DBuilder WithStaticUsage() => this;
		public Texture Finish() => new();
	}
	public class Bitmap : IDisposable
	{
		public static Bitmap CreateFromBytes( byte[] d ) => new();
		public Texture ToTexture( bool mips = true ) => new();
		public void Dispose() { }
	}
	public class SoundFile
	{
		public static SoundFile FromWav( string n, ReadOnlySpan<byte> d ) => new();
		public static SoundFile FromOgg( string n, ReadOnlySpan<byte> d ) => new();
		public static SoundFile FromMp3( string n, ReadOnlySpan<byte> d ) => new();
	}
	public abstract class BaseFileSystem
	{
		public abstract Stream OpenRead( string path );
		public abstract bool FileExists( string path );
		public abstract IEnumerable<string> FindFile( string folder, string pattern, bool recursive = false );
	}
}

namespace Sandbox.Mounting
{
	public enum ResourceType { Texture, Sound, Model, Material, Scene }
	public class InitializeContext
	{
		public bool IsAppInstalled( long id ) => true;
		public BaseFileSystem GetFileSystem( long id ) => null;
	}
	public class MountContext { public void Add( ResourceType t, string path, ResourceLoader loader ) { } }
	public abstract class ResourceLoader { public string Path { get; set; } protected abstract object Load(); }
	public abstract class ResourceLoader<T> : ResourceLoader where T : BaseGameMount { public T Host { get; set; } }
	public abstract class BaseGameMount
	{
		public abstract string Ident { get; }
		public abstract string Title { get; }
		public virtual long? SteamAppId => null;
		public bool IsInstalled { get; protected set; }
		public bool IsMounted { get; protected set; }
		protected abstract void Initialize( InitializeContext context );
		protected abstract Task Mount( MountContext context );
	}
}
