import './Aurora.css';

/** O fundo animado do painel (a mesma aurora da janela do cliente). Só enfeite: fica fora da leitura de tela. */
export function Aurora() {
  return (
    <div className="aurora" aria-hidden="true">
      <div className="aurora__band aurora__band--blue" />
      <div className="aurora__band aurora__band--purple" />
      <div className="aurora__band aurora__band--pink" />
      <div className="aurora__band aurora__band--mix" />
    </div>
  );
}
