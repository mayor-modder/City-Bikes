import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';

async function loadInspectors() {
  let messages = '{}';
  const api={bindValue:(_,name)=>name,useValue:key=>key==='messages'?messages:null};
  const createElement=(type,props,...children)=>({type,props,children});
  const context=vm.createContext({console,window:{React:{createElement},'cs2/api':api}});
  const mod=new vm.SourceTextModule(fs.readFileSync(new URL('./CityBikes.mjs',import.meta.url),'utf8'),{context});
  await mod.link(()=>{});await mod.evaluate();
  let components;
  mod.namespace.default({get:(_,name)=>name,extend:(_,name,cb)=>{
    if(name==='selectedInfoSectionComponents')components=cb({});
  }});
  return {
    setMessages(raw) { messages = raw; },
    stock: components['Bikeshareprototype.BikeInventorySection'],
    rental: components['Bikeshareprototype.SharedRentalSection']
  };
}

test('partial localization, reordered counts, and English fallback', async () => {
  const { stock, setMessages } = await loadInspectors();
  setMessages(JSON.stringify({ 'ui.stock':'Véhicules disponibles','ui.vehicles':'Capacité {capacity}, disponibles {count}' }));
  const view=()=>stock({kind:'station',amount:3,capacity:8,status:'Station initializing'}).children;
  assert.equal(view()[0].props.left,'Véhicules disponibles');
  assert.equal(view()[1].children[0],'Capacité 8, disponibles 3');
  assert.equal(view()[2].props.left,'Status');
  setMessages('{}');
  assert.equal(view()[0].props.left,'Vehicles available');
  assert.equal(view()[1].children[0],'3 / 8 vehicles');
  setMessages('invalid JSON');
  assert.equal(view()[0].props.left,'Vehicles available');
});

test('open inspectors follow every bundled language and switch back to English', async () => {
  const { stock, rental, setMessages } = await loadInspectors();
  const states = {
    'Collecting vehicles': 'CityBikesCollecting',
    'Loading vehicles': 'CityBikesLoading',
    'Collection delayed': 'CityBikesCollectionDelayed',
    'Finding delivery route': 'CityBikesFindingDeliveryRoute',
    'Delivery delayed': 'CityBikesDeliveryDelayed',
    'Delivering vehicles': 'CityBikesDelivering',
    'Returning to depot': 'CityBikesReturning',
    'Recovering cargo': 'CityBikesRecovering',
    'Waiting for service': 'CityBikesWaiting'
  };
  const root = new URL('../Locales/', import.meta.url);
  const languages = fs.readdirSync(root, { withFileTypes: true }).filter(d => d.isDirectory()).map(d => d.name);
  assert.equal(languages.length, 15);
  assert.ok(languages.includes('da-DK') && languages.includes('sv-SE'));
  assert.ok(languages.includes('nl-NL'));
  for (const id of [...languages, 'en-US']) {
    const dict = JSON.parse(fs.readFileSync(new URL(id + '/CityBikes.json', root), 'utf8'));
    const panel = Object.entries(dict).filter(([key]) => /^(ui|state|inspector)\./.test(key));
    setMessages(id === 'en-US' ? '{}' : JSON.stringify(Object.fromEntries(panel)));
    const station = stock({ kind: 'station', amount: 1, capacity: 8, publicParked: 6, publicCapacity: 30 }).children;
    assert.equal(station[0].props.left, dict['ui.stock'], id);
    assert.equal(station[1].children[0], dict['ui.vehicles'].replace('{count}', '1').replace('{capacity}', '8'), id);
    assert.equal(station[4].props.left, dict['ui.incoming'], id);
    assert.equal(station[5].props.left, dict['ui.stationRentals'], id);
    assert.equal(station[6].props.left, dict['ui.parking'], id);
    assert.equal(station[7].children[0], dict['ui.spaces'].replace('{count}', '6').replace('{capacity}', '30'), id);
    for (const [status, key] of Object.entries(states)) {
      const truck = stock({ kind: 'vehicle', amount: 4, capacity: 120, status,
        destinationLabel: 'Delivery destination' }).children;
      assert.equal(truck[0].props.left, dict['ui.cargo'], id);
      assert.equal(truck[2].props.left, dict['ui.status'], id);
      assert.equal(truck[2].props.right, dict['state.' + key], id);
      assert.equal(truck[3].props.left, dict['inspector.destination'], id);
      assert.equal(truck[3].props.right, dict['ui.awaiting'], id);
    }
    const lease = rental({ status: 'Rented', renter: { value: 'rider' } }).children;
    assert.equal(lease[0].props.left, dict['ui.renter'], id);
    assert.equal(lease[1].props.right, dict['ui.removed'], id);
    assert.equal(lease[2].props.right, dict['ui.rented'], id);
    assert.equal(rental({ status: 'Available' }).children[2].props.right, dict['ui.available'], id);
  }
});
