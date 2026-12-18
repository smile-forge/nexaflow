namespace Nexaflow.Media.Pictures.Metadata;

/// <summary>
/// One container's metadata: lifted out of a file into <see cref="MetadataBlocks"/>, and put into a freshly encoded file
/// of that container — the encoders write pixels only, and this is where everything else goes back in.
/// </summary>
public interface IPictureMetadata
{
    MetadataBlocks Read(byte[] file);

    byte[] Write(byte[] encoded, MetadataBlocks blocks);
}
