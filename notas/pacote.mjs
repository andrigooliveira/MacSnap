// node pacote.mjs <pasta com app/> <versao> <notas> <desinstalar.exe> <projeto>
import fs from 'fs';import {execFileSync} from 'child_process';import crypto from 'crypto';
const [d,v,notas,des,proj]=process.argv.slice(2);
fs.copyFileSync(proj+'/LICENSE',d+'/app/LICENSE');fs.copyFileSync(des,d+'/app/Desinstalar.exe');
fs.writeFileSync(d+'/app/arquivos.txt',fs.readdirSync(d+'/app').filter(f=>f!='arquivos.txt').join('\r\n')+'\r\n');
execFileSync('powershell',['-NoProfile','-Command',`Compress-Archive '${d}/app/*' '${d}/MacSnap.zip'`]);
const h=crypto.createHash('sha256').update(fs.readFileSync(d+'/MacSnap.zip')).digest('hex');
const a=execFileSync('dotnet',['run','--no-build','--project',proj+'/testes','--','assinar',proj+'/atualizacoes.pem',v,h]).toString().trim();
fs.writeFileSync(d+'/versao.json',JSON.stringify({versao:v,notas,sha256:h,assinatura:a},null,2)+'\n');
console.log(fs.readFileSync(d+'/versao.json','utf8'),fs.statSync(d+'/MacSnap.zip').size);
