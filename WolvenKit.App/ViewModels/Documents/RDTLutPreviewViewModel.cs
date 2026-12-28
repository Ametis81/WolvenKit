using WolvenKit.RED4.Types;

namespace WolvenKit.App.ViewModels.Documents;

public sealed class RDTLutPreviewViewModel(RedDocumentViewModel parent, CBitmapTexture texture)
    : RedDocumentTabViewModel(parent, "LUT Preview")
{
    public CBitmapTexture Texture { get; } = texture;
    public override ERedDocumentItemType DocumentItemType => ERedDocumentItemType.W2rcBuffer;
}
