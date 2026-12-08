import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { copyFile, mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { promisify } from 'node:util';
import { setTimeout as delay } from 'node:timers/promises';
import test from 'node:test';

test('a start request returns while its monitor is still running', { skip: process.platform !== 'win32' }, async () => {
  const root = await mkdtemp(path.join(tmpdir(), 'envguard-monitor-test-'));
  const backend = path.join(root, 'scripts');
  const workers = path.join(root, 'desktop', 'network-watch');
  await mkdir(backend); await mkdir(workers, { recursive: true });
  await copyFile(new URL('./desktop-network-watch.mjs', import.meta.url), path.join(backend, 'bridge.mjs'));
  const fixture = path.join(workers, 'Fixture.cs');
  await writeFile(fixture, `using System; using System.IO; using System.Threading;
class Fixture {
  static void Main(string[] args) {
    string dir=AppDomain.CurrentDomain.BaseDirectory;
    if(args[0]=="--supervise") {
      File.WriteAllText(Path.Combine(dir,"state"),"running");
      for(int i=0;i<80 && !File.Exists(Path.Combine(dir,"stop"));i++) Thread.Sleep(100);
      File.WriteAllText(Path.Combine(dir,"state"),"done"); return;
    }
    using(var output=new StreamWriter(Console.OpenStandardOutput())) output.WriteLine("{\\"ok\\":true,\\"startMonitor\\":true}");
  }
}`);
  try {
    const compiler = path.join(process.env.SystemRoot, 'Microsoft.NET/Framework64/v4.0.30319/csc.exe');
    await promisify(execFile)(compiler, ['/nologo','/target:winexe','/out:' + path.join(workers,'EnvGuardNetworkMonitor.exe'),fixture], {windowsHide:true});
    const { desktopNetworkWatch } = await import(pathToFileURL(path.join(backend, 'bridge.mjs')));
    await assert.rejects(desktopNetworkWatch({action:'invalid'}));
    await assert.rejects(desktopNetworkWatch({action:'enroll',localOnly:true,digest:'x'}));
    assert.equal((await desktopNetworkWatch({action:'start'})).ok,true);
    let observed;
    for(let i=0;i<40 && !observed;i++) {
      observed=await readFile(path.join(workers,'state'),'utf8').catch(()=>null);
      if(!observed) await delay(50);
    }
    assert.equal(observed,'running');
  } finally {
    await writeFile(path.join(workers,'stop'),'1');
    for(let i=0;i<30;i++) {
      const state=await readFile(path.join(workers,'state'),'utf8').catch(()=>null);
      if(state===null || state==='done') break;
      await delay(80);
    }
    await rm(root,{recursive:true,force:true,maxRetries:20,retryDelay:100});
  }
});
