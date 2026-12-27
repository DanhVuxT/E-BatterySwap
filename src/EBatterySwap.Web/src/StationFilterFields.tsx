export function StationFilterFields(){return <>
 <label>Kết nối<select name="connectionStatus"><option value="">Tất cả</option><option value="Online">Trực tuyến</option><option value="Offline">Ngoại tuyến</option></select></label>
 <label>Pin sẵn sàng<select name="hasReadyBatteries"><option value="">Tất cả</option><option value="true">Còn pin sẵn sàng</option><option value="false">Không có pin sẵn sàng</option></select></label>
 <label>Vĩ độ tìm gần<input name="latitude" type="number" step="any" min={-90} max={90}/></label>
 <label>Kinh độ tìm gần<input name="longitude" type="number" step="any" min={-180} max={180}/></label>
 <label>Bán kính (km)<input name="radiusKm" type="number" step="any" min={0.001} max={20050}/></label>
 </>;}
