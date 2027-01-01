const id=location.hash.slice(1);
if(/^[0-9a-f-]{36}$/.test(id))document.title='EdgeMusic-'+id;
