// Runs the whole test suite in independent parts, spread over several machines.
//   node run-tests.js run <machine> <machines> [parts at a time]   runs this machine's share, results in TestResults
//   node run-tests.js sum <folder>                                 adds up the results of all machines
// Every test belongs to exactly one part: a new test falls into "rest" (or into the part its name fits).
const fs = require('fs'), path = require('path'), { spawn } = require('child_process');
const source = path.resolve(__dirname, '..', '..', 'SourceCode');

function parts() {
    const list = [];
    // cost: about how many seconds of one core it takes, only used to share the work out evenly (measured on GitHub)
    const add = (name, cost, filter, project = 'AgOpenGPS.Tests', more = {}) => list.push({ name, cost, filter, project, ...more });

    // the firmware repository lies beside this one only on the first machine; the NTRIP tests keep to times, nothing runs beside them
    add('AgLibrary', 52, '', 'AgLibrary.Tests', { machine: 1 });
    add('Ntrip', 200, '', 'AgLibrary.Ntrip.Tests', { machine: 1, alone: true });
    add('Core', 10, '', 'AgOpenGPS.Core.Tests');

    const full = 'FullyQualifiedName';
    const shapes = {
        Pond: [79, 75, 114], Notch: [62, 70, 66], LShape: [38, 61, 64], CurvedSide: [83, 56, 55], Pentagon: [47, 34, 47],
        Rectangle: [47, 37, 40], Turned37: [31, 21, 34], SkewedEnd: [41, 50, 46], Parallelogram: [68, 43, 36], Triangle: [42, 30, 19],
        Diamond: [41, 13, 24], Clockwise: [47, 22, 36], Recorded: [29, 30, 59], NarrowStrip: [37, 17, 30], Tiny: [12, 8, 23]
    };
    let others = '';
    for (const [shape, [drill, disc, rest]] of Object.entries(shapes)) {
        const plan = `Name~Plan_${shape}_`;
        add(`${shape}_drill`, drill, `${plan}&Name~Drill3m`);
        add(`${shape}_disc`, disc, `${plan}&Name~Disc6m`);
        add(`${shape}_rest`, rest, `${plan}&Name!~Disc6m&Name!~Drill3m`);
        others += `&Name!~Plan_${shape}_`;
    }

    const field = `${full}~FieldTractorTests`;
    const hours = 'HoursOfWork_TheSensors', slow = 'ItComesOntoTheLineSlowly', worse = 'NothingIsHeldWorse', steep = 'ComingOnSteeply';
    for (let i = 0; i < 4; i++) add(`field_hours${i}`, 50, `${full}~${hours}&Name~\\(${i}\\)`);
    add('field_slowly', 67, `${full}~${slow}`);
    add('field_worse6', 125, `${field}&${full}~${worse}&Name!~12`);
    add('field_worse12', 58, `${field}&${full}~${worse}&Name~12`);
    add('field_steep', 110, `${field}&${full}~${steep}`);
    add('field', 154, `${field}&${full}!~${hours}&${full}!~${slow}&${full}!~${worse}&${full}!~${steep}`);
    others += `&${full}!~FieldTractorTests`;

    const tuned = `${full}~AutoTuneFieldTests`;
    add('tunefield_a', 46, `${tuned}&(Name~Well|Name~Everything|Name~Slow)`);
    add('tunefield_b', 50, `${tuned}&Name!~Well&Name!~Everything&Name!~Slow`);
    add('comparison', 5, `${full}~Comparison${others}`);
    add('tune', 20, `${full}!~Comparison&${full}~Tune&${full}!~AutoTuneFieldTests${others}`);
    add('rest', 61, `${full}!~Comparison&${full}!~Tune${others}`);
    return list;
}

// the longest parts first, each to the machine with the least to do
function shareOf(machine, machines) {
    const load = Array(machines).fill(0), mine = [];
    for (const p of parts().sort((a, b) => (b.machine ? 1 : 0) - (a.machine ? 1 : 0) || b.cost - a.cost)) {
        const m = p.machine ? p.machine - 1 : load.indexOf(Math.min(...load));
        load[m] += p.cost;
        if (m === machine - 1) mine.push(p);
    }
    return mine;
}

function run(p, results) {
    return new Promise(done => {
        const dll = path.join(source, p.project, 'bin', 'Release', 'net48', `${p.project}.dll`);
        const args = ['test', dll, '--logger', `trx;LogFileName=${p.name}.trx`, '--results-directory', results];
        if (p.filter) args.push('--filter', p.filter);
        const started = Date.now();
        let output = '';
        const child = spawn('dotnet', args);
        child.stdout.on('data', d => output += d);
        child.stderr.on('data', d => output += d);
        child.on('close', code => {
            console.log(`${p.name}: ${code === 0 ? 'ok' : 'FAILED'}, ${Math.round((Date.now() - started) / 1000)} s`);
            if (code !== 0) console.log(output);
            done(code === 0);
        });
    });
}

async function runShare(machine, machines, atOnce) {
    const results = path.join(source, 'TestResults');
    fs.rmSync(results, { recursive: true, force: true });
    const mine = shareOf(machine, machines), queue = mine.filter(p => !p.alone);
    let good = true;
    for (const p of mine.filter(p => p.alone)) good = await run(p, results) && good;
    await Promise.all(Array.from({ length: atOnce }, async () => {
        for (let p; (p = queue.shift());) good = await run(p, results) && good;
    }));
    process.exit(good ? 0 : 1);
}

function sum(folder) {
    const files = fs.readdirSync(folder, { recursive: true }).map(String).filter(f => f.endsWith('.trx'));
    let total = 0;
    const count = {}, seen = new Map(), failed = [], twice = [];
    for (const f of files) {
        const text = fs.readFileSync(path.join(folder, f), 'utf8');
        for (const m of text.matchAll(/<UnitTestResult ([^>]*)>/g)) {
            const get = key => (m[1].match(new RegExp(`\\b${key}="([^"]*)"`)) || [])[1];
            const outcome = get('outcome'), id = get('testId'), name = get('testName');
            count[outcome] = (count[outcome] || 0) + 1;
            total++;
            if (!seen.has(id)) seen.set(id, f);
            else if (seen.get(id) !== f) twice.push(name);   // (tests of the same name in one part are different ones)
            if (outcome === 'Failed') failed.push(name);
        }
    }
    const names = files.map(f => path.basename(f, '.trx'));
    const missing = parts().map(p => p.name).filter(n => !names.includes(n));
    const lines = [`### ${total} tests: ` + Object.entries(count).map(([k, v]) => `${v} ${k}`).join(', ')];
    if (failed.length) lines.push('', 'Failed:', ...failed.map(n => `- \`${n}\``));
    if (missing.length) lines.push('', 'Parts without a result: ' + missing.join(', '));
    if (twice.length) lines.push('', 'Run more than once: ' + twice.join(', '));
    console.log(lines.join('\n'));
    if (process.env.GITHUB_STEP_SUMMARY) fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, lines.join('\n') + '\n');
    process.exit(failed.length || missing.length || twice.length || !total ? 1 : 0);
}

const [mode, a, b, c] = process.argv.slice(2);
if (mode === 'run') runShare(Number(a), Number(b), Number(c || 4));
else if (mode === 'sum') sum(a);
else if (mode === 'plan') for (let i = 1; i <= Number(a); i++) console.log(i, shareOf(i, Number(a)).reduce((s, p) => s + p.cost, 0), shareOf(i, Number(a)).map(p => p.name).join(' '));
else { console.error('run-tests.js run|sum|plan'); process.exit(2); }
