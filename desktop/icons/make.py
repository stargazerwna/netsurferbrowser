# Makes the icons from the icon of the Windows version: python3 icons/make.py. The frame is enlarged; the letters come sharp from netsurfer.webp.
from PIL import Image
import os
here = os.path.dirname(os.path.abspath(__file__)); assets = os.path.join(here, '../../src/NetSurfer/Assets/')
ico = Image.open(assets + 'netsurfer.ico'); ico.size = (256, 256)
big = ico.convert('RGBA').resize((1024, 1024), Image.LANCZOS)
logo = Image.open(assets + 'netsurfer.webp').convert('RGBA'); logo = logo.crop(logo.getchannel('A').point(lambda a: 255 if a > 60 else 0).getbbox())
# Where the letters are in the 256 pixel icon, four times enlarged.
x0, y0, x1, y1 = 166, 105, 900, 884
letters = logo.resize((x1 - x0, y1 - y0), Image.LANCZOS); big.alpha_composite(letters, (x0, y0))
big.resize((512, 512), Image.LANCZOS).save(os.path.join(here, 'icon.png'))
# A Mac icon leaves room around it.
mac = Image.new('RGBA', (1024, 1024)); mac.alpha_composite(big.resize((848, 848), Image.LANCZOS), (88, 88)); mac.save(os.path.join(here, 'icon.icns'))
