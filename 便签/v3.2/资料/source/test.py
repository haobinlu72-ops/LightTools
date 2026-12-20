from playwright.sync_api import sync_playwright
from pathlib import Path
with sync_playwright() as pw:
 b=pw.chromium.launch(executable_path='/tmp/chromium',args=['--no-sandbox'])
 p=b.new_page(viewport={'width':360,'height':245})
 p.on('pageerror',lambda e: print('ERROR',e))
 p.on('console',lambda x:print(x.text[:180]))
 p.add_init_script("""window.chrome={};window.chrome.webview=new EventTarget();chrome.webview.postMessage=m=>{console.log(JSON.stringify(m));window.last=m};window.loadNote=text=>chrome.webview.dispatchEvent(new MessageEvent('message',{data:{cfg:{path:'x',name:'复习.txt',recent:[],render:true,convert:true,complete:true,pin:true},text}}))""")
 p.goto(Path('v3/ui/index.html').resolve().as_uri())
 load=lambda t:p.evaluate('s=>loadNote(s)',t)
 wait=p.wait_for_timeout
 k=p.keyboard
 load('')
 k.type('/f');wait(200);print(p.locator('body').inner_text())
 k.type('rac');wait(150);k.press('Tab');k.type('a+b');k.press('Tab');k.type('c+d');k.press('Tab');wait(850)
 print(p.locator('body').inner_text())
 assert p.evaluate('last.text')==r'$\frac{a+b}{c+d}$'
 assert p.locator('.eq').count()==1
 p.locator('.eq').click();wait(250);assert not p.locator('.eq').count()
 load(r'中国 $x$ \(\alpha\) $$\int_0^1 x$$ \[\begin{pmatrix}a&b\\c&d\end{pmatrix}\] $\badcommand$')
 wait(500);print(p.locator('body').inner_text());assert p.locator('.eq').count()==4
 load('');k.type(r'\alpha ');wait(700);assert p.evaluate('last.text')=='α'
 load('');k.type('$x+/frac');wait(120);k.press('Tab');k.type('1');k.press('Tab');k.type('2');k.press('Tab');k.type('$');wait(730);assert p.evaluate('last.text')==r'$x+\frac{1}{2}$'
 load('');k.type('/frac');k.press('Tab');k.type('a');k.press('Tab');k.type('b');k.press('Shift+Tab');k.type('z');k.press('Tab');k.press('Tab');wait(750);assert p.evaluate('last.text')==r'$\frac{z}{b}$'
 load('');k.type('/pmatrix');wait(120);k.press('Enter')
 for i in '1234':k.type(i);k.press('Tab')
 wait(755);assert p.locator('.eq').count()==1
 load('');k.type('https://site/f');wait(155);assert not p.locator('.cm-tooltip-autocomplete').count()
 load('');k.type('/f');wait(170);k.press('ArrowDown');k.press('Enter');k.type('x');k.press('Tab');wait(750);assert 'lfloor' in p.evaluate('last.text')
 load('');k.type('/f');wait(170);k.press('Escape');wait(150);assert not p.locator('.cm-tooltip-autocomplete').count()
 load('');k.type('/f');wait(160);p.locator('.cm-completionLabel').first.click();k.type('y');k.press('Tab');k.type('z');k.press('Tab');wait(750);assert p.evaluate('last.text')==r'$\frac{y}{z}$'
 load('');k.type('/frac');wait(175);k.press('Tab');k.press('Control+z');wait(750);print('undo',p.evaluate('last.text'))
 load('');k.type('a');k.press('Control+Shift+s');wait(140);assert p.evaluate('last.action')=='as'
 print('PASS')
 load('');k.type(r'\alpha ');k.press('Control+z');wait(720);print('undo convert',p.evaluate('last.text'))
 load('');k.type('/f');wait(100);k.press('Tab');k.type('x');k.press('Tab');k.type('y');k.press('Tab');wait(710)
 assert p.evaluate('last.text')==r'$\frac{x}{y}$'
 load('');p.locator('#symbols').click();p.locator('button.sym').first.click();wait(760);assert p.evaluate('last.text')=='α'
