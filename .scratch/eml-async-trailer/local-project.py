# Makes a project file that takes every library from the installed add-on or Playnite itself, so nothing has to be downloaded.
# usage: local-project.py <Playnite folder>
import re,os,glob,sys
P=sys.argv[1].replace('\\','/').rstrip('/'); E=glob.glob(P+'/Extensions/ExtraMetadataLoader_*')[0].replace('\\','/')
s=open('ExtraMetadataLoader.csproj',encoding='utf-8-sig').read()
s=re.sub(r'<Target Name="EnsureNuGetPackageBuildImports".*?</Target>','',s,flags=re.S); s=re.sub(r'<PostBuildEvent>.*?</PostBuildEvent>','',s)
def hint(m):
    n=os.path.basename(m[1].replace('\\','/'))
    for d in (E,P):
        if os.path.exists(f'{d}/{n}'): return f'<HintPath>{d}/{n}</HintPath><SpecificVersion>False</SpecificVersion><Private>False</Private>'
    print('missing',n); return m[0]
s=re.sub(r'<HintPath>(.*?)</HintPath>',hint,s); open('Local.csproj','w',encoding='utf-8').write(s)
