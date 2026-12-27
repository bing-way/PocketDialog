"""Validate test output only. Requires pypdf, Pillow, pypdfium2 and zxing-cpp."""
from hashlib import sha256
from pathlib import Path
import sys
from PIL import Image
import pypdfium2 as pdfium
from pypdf import PdfReader
import zxingcpp

path = Path(sys.argv[1])
result=zxingcpp.read_barcode(Image.open(path / 'qr.png'))
assert result is not None
assert sha256(result.text.encode('ascii')).hexdigest() == (path / 'qr.sha256').read_text()
print('PASS QR decoded to exact local URL')
doc=PdfReader(path / 'review.pdf',strict=True)
assert len(doc.pages)==3
assert [int(page.mediabox.width) for page in doc.pages] == [595,595,842]
assert (path / 'review.pdf').read_bytes() == (path / 'returned.pdf').read_bytes()
with pdfium.PdfDocument(path / 'review.pdf') as view:
    for i in range(len(view)):
        page=view[i]
        image=page.render(scale=.65).to_pil()
        assert max(image.getextrema()[0])>220 and min(image.getextrema()[0])<90
        image.save(path / ('page-%s.png'%(i+1)))
        page.close()
print('PASS PDF 3 readable pages, rotation, byte-identical roundtrip')
